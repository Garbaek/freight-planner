using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FreightCopilot;

// What the game writes to LIVE\Game.log that matters for hauling and trading. The log is the game's own debug
// output: its lines can change with any patch, so every pattern here is optional and an unknown line is ignored.
public abstract record GameLogEvent(DateTime Utc);

// The first lines of a new Game.log. The game writes a new file on every start, so this is also "the game restarted".
public sealed record LogSessionStarted(DateTime Utc, string SessionId) : GameLogEvent(Utc);

// Sent when a contract is accepted, and again for every active contract when the player logs in after a restart.
public sealed record LogContractAccepted(DateTime Utc, string MissionId, string Title) : GameLogEvent(Utc);

// "Deliver 0/7 SCU of Carbon to Baijini Point". Null when the objective is not a cargo delivery.
public sealed record LogDelivery(int Delivered, int Total, string Commodity, string Destination);

public sealed record LogObjective(DateTime Utc, string MissionId, string ObjectiveId, string Text, bool Completed, LogDelivery? Delivery) : GameLogEvent(Utc);

// The server's own word that a cargo objective is done: "pickup_<id>_0" when all the cargo was collected,
// "dropoff_<id>_0" when it was delivered. A pickup has no HUD notice of its own, so this is the only sign of it.
public sealed record LogObjectiveDone(DateTime Utc, string MissionId, string ObjectiveId) : GameLogEvent(Utc);

// Lost is the player's own answer for a contract the log lost track of; Gone is a contract the game stopped
// announcing after two restarts in a row, which is what one that expired while the game was closed looks like.
public enum LoggedOutcome { Active, Completed, Failed, Abandoned, Expired, Withdrawn, Lost, Gone }

public sealed record LogContractEnded(DateTime Utc, string MissionId, LoggedOutcome Outcome, string Title = "") : GameLogEvent(Utc);

// "Awarded 45500 aUEC". The game does not say which contract paid it; it follows the Contract Complete notice.
public sealed record LogAwarded(DateTime Utc, int Auec) : GameLogEvent(Utc);

// One commodity kiosk request. The log has the request only, not the terminal's answer, so a trade the kiosk
// refused would look the same; the UI calls these "read from the game log" and leaves them editable.
public sealed record LogCommodityTrade(DateTime Utc, bool Buy, string Shop, string Kiosk, string ResourceGuid, double Scu, double Total) : GameLogEvent(Utc)
{
    public double PricePerScu => Scu > 0 ? Total / Scu : 0;
    public string Fingerprint => string.Create(CultureInfo.InvariantCulture, $"{Utc:O}|{(Buy ? "B" : "S")}|{Kiosk}|{ResourceGuid}|{Scu:0.##}|{Total:0.##}");
}

public sealed record LogQuantum(DateTime Utc, string Ship, string Destination, bool Arrived) : GameLogEvent(Utc);

public sealed class GameLogParser
{
    private static readonly Regex Stamp = new(@"^<(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.\d+)?Z)>\s?(.*)$", RegexOptions.Compiled);
    private static readonly Regex Session = new(@"@session:\s*'([0-9a-fA-F-]{16,})'", RegexOptions.Compiled);
    private static readonly Regex Notification = new(@"<SHUDEvent_OnNotification> Added notification ""(.*?)"" \[\d+\] to queue\..*?MissionId: \[([0-9a-fA-F-]{36})\], ObjectiveId: \[([^\]]*)\]",
        RegexOptions.Compiled | RegexOptions.Singleline);
    private static readonly Regex Delivery = new(@"^Deliver (\d+)/(\d+) SCU of (.+?) to (.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Awarded = new(@"^Awarded ([\d,.]+) aUEC", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex MissionEnded = new(@"MissionEnded push message for: mission_id ([0-9a-fA-F-]{36}) - mission_state MISSION_STATE_([A-Z_]+)", RegexOptions.Compiled);
    private static readonly Regex EndMission = new(@"<EndMission> Ending mission for player\. MissionId\[([0-9a-fA-F-]{36})\].*?CompletionType\[(\w+)\]", RegexOptions.Compiled);
    private static readonly Regex ObjectiveUpserted = new(@"<ObjectiveUpserted> Received ObjectiveUpserted push message for: mission_id ([0-9a-fA-F-]{36}) - objective_id (\S+) - state MISSION_OBJECTIVE_STATE_COMPLETED", RegexOptions.Compiled);
    private static readonly Regex Field = new(@"(\w+)\[([^\]]*)\]", RegexOptions.Compiled);
    private static readonly Regex QuantumTarget = new(@"\| ([A-Za-z0-9_]+?)(?:_\d+)?\[\d+\]\|CSCItemNavigation::OnPlayerSelectedQuantumTarget\|Player has selected point (\S+) as their destination", RegexOptions.Compiled);
    private static readonly Regex QuantumArrived = new(@"\| ([A-Za-z0-9_]+?)(?:_\d+)?\[\d+\]\|CSCItemNavigation::OnQuantumDriveArrived\|Quantum Drive has arrived at final destination", RegexOptions.Compiled);
    private const string NoMission = "00000000-0000-0000-0000-000000000000";

    // A notification whose text runs over several lines ("Objective Complete: Go to Hurston Cave\n: " [18] to queue…).
    private string? _pending;
    private int _pendingLines;

    public void Reset() => (_pending, _pendingLines) = (null, 0);

    public GameLogEvent? Feed(string line)
    {
        var stamp = Stamp.Match(line);
        if (!stamp.Success) return null;
        if (!DateTime.TryParse(stamp.Groups[1].Value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var utc))
            return null;
        var text = stamp.Groups[2].Value;

        if (_pending is not null)
        {
            var joined = _pending + "\n" + text;
            if (Notification.Match(joined) is { Success: true } multi)
            {
                Reset();
                return FromNotification(utc, multi);
            }
            // Gives up after a few lines so one odd line cannot swallow the rest of the log.
            if (++_pendingLines < 4 && !text.Contains("<SHUDEvent_OnNotification>", StringComparison.Ordinal)) { _pending = joined; return null; }
            Reset();
        }

        if (text.Contains("<SHUDEvent_OnNotification> Added notification", StringComparison.Ordinal))
        {
            if (Notification.Match(text) is { Success: true } single) return FromNotification(utc, single);
            (_pending, _pendingLines) = (text, 0);
            return null;
        }
        if (text.Contains("@session:", StringComparison.Ordinal) && Session.Match(text) is { Success: true } session)
            return new LogSessionStarted(utc, session.Groups[1].Value.ToLowerInvariant());
        if (text.Contains("<MissionEnded>", StringComparison.Ordinal) && MissionEnded.Match(text) is { Success: true } ended &&
            Outcome(ended.Groups[2].Value) is { } state)
            return new LogContractEnded(utc, ended.Groups[1].Value.ToLowerInvariant(), state);
        if (text.Contains("<EndMission>", StringComparison.Ordinal) && EndMission.Match(text) is { Success: true } end &&
            Outcome(end.Groups[2].Value) is { } completion)
            return new LogContractEnded(utc, end.Groups[1].Value.ToLowerInvariant(), completion);
        if (text.Contains("<ObjectiveUpserted>", StringComparison.Ordinal) && ObjectiveUpserted.Match(text) is { Success: true } upserted)
            return new LogObjectiveDone(utc, upserted.Groups[1].Value.ToLowerInvariant(), upserted.Groups[2].Value);
        if (text.Contains("SendCommodityBuyRequest>", StringComparison.Ordinal) || text.Contains("SendCommoditySellRequest>", StringComparison.Ordinal))
            return Trade(utc, text);
        if (text.Contains("OnPlayerSelectedQuantumTarget", StringComparison.Ordinal) && QuantumTarget.Match(text) is { Success: true } target)
            return new LogQuantum(utc, target.Groups[1].Value, target.Groups[2].Value, false);
        if (text.Contains("OnQuantumDriveArrived", StringComparison.Ordinal) && QuantumArrived.Match(text) is { Success: true } arrived)
            return new LogQuantum(utc, arrived.Groups[1].Value, "", true);
        return null;
    }

    private static GameLogEvent? FromNotification(DateTime utc, Match match)
    {
        var message = match.Groups[1].Value.Replace('\n', ' ').Trim();
        var mission = match.Groups[2].Value.ToLowerInvariant();
        var objective = match.Groups[3].Value.Trim();
        var colon = message.IndexOf(':');
        if (colon <= 0) return null;
        var kind = message[..colon].Trim();
        // "Contract Accepted:  Rookie Rank - Direct Extra Small Cargo Haul: " ends with the separator the HUD puts before its body.
        var body = Regex.Replace(message[(colon + 1)..], @"\s+", " ").Trim().TrimEnd(':').Trim();

        if (kind.StartsWith("Awarded", StringComparison.OrdinalIgnoreCase) && Awarded.Match(message) is { Success: true } award &&
            int.TryParse(award.Groups[1].Value.Replace(",", "").Replace(".", ""), NumberStyles.None, CultureInfo.InvariantCulture, out var auec))
            return new LogAwarded(utc, auec);
        if (mission == NoMission) return null;
        return kind switch
        {
            "Contract Accepted" => new LogContractAccepted(utc, mission, body),
            "Contract Complete" => new LogContractEnded(utc, mission, LoggedOutcome.Completed, body),
            "Contract Failed" => new LogContractEnded(utc, mission, LoggedOutcome.Failed, body),
            "Contract Withdrawn" => new LogContractEnded(utc, mission, LoggedOutcome.Withdrawn, body),
            "Contract Abandoned" => new LogContractEnded(utc, mission, LoggedOutcome.Abandoned, body),
            "Contract Expired" => new LogContractEnded(utc, mission, LoggedOutcome.Expired, body),
            "New Objective" => new LogObjective(utc, mission, objective, body, false, ParseDelivery(body)),
            "Objective Complete" => new LogObjective(utc, mission, objective, body, true, ParseDelivery(body)),
            _ => null
        };
    }

    public static LogDelivery? ParseDelivery(string text)
    {
        var match = Delivery.Match(text.Trim());
        if (!match.Success || !int.TryParse(match.Groups[1].Value, out var delivered) || !int.TryParse(match.Groups[2].Value, out var total) || total <= 0)
            return null;
        return new LogDelivery(delivered, total, match.Groups[3].Value.Trim(), match.Groups[4].Value.Trim());
    }

    private static LoggedOutcome? Outcome(string value) => value.ToUpperInvariant() switch
    {
        "COMPLETED" or "COMPLETE" => LoggedOutcome.Completed,
        "FAILED" or "FAIL" => LoggedOutcome.Failed,
        "ABANDONED" or "ABANDON" => LoggedOutcome.Abandoned,
        "EXPIRED" => LoggedOutcome.Expired,
        "WITHDRAWN" or "DEACTIVATE" => LoggedOutcome.Withdrawn,
        _ => null
    };

    // The fields are read by name, so a patch that reorders them still parses.
    private static LogCommodityTrade? Trade(DateTime utc, string text)
    {
        var buy = text.Contains("SendCommodityBuyRequest>", StringComparison.Ordinal);
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match field in Field.Matches(text)) fields.TryAdd(field.Groups[1].Value, field.Groups[2].Value.Trim());
        if (!fields.TryGetValue("resourceGUID", out var guid) || guid.Length < 8 || !fields.TryGetValue("quantity", out var quantityText)) return null;
        var centi = quantityText.EndsWith("cSCU", StringComparison.OrdinalIgnoreCase);
        if (!double.TryParse(quantityText.Replace("cSCU", "", StringComparison.OrdinalIgnoreCase).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var quantity) ||
            !double.TryParse(fields.GetValueOrDefault(buy ? "price" : "amount"), NumberStyles.Float, CultureInfo.InvariantCulture, out var total) ||
            quantity <= 0 || total <= 0 || !double.IsFinite(quantity) || !double.IsFinite(total))
            return null;
        return new LogCommodityTrade(utc, buy, fields.GetValueOrDefault("shopName") ?? "", fields.GetValueOrDefault("kioskId") ?? "",
            guid.ToLowerInvariant(), centi ? quantity / 100 : quantity, total);
    }

    // "SCShop_Levski_CargoOffice_Commodities" → "Levski Cargo Office Commodities".
    public static string ShopLabel(string shop)
    {
        var name = Regex.Replace(shop, @"^SCShop_", "");
        name = Regex.Replace(name.Replace('_', ' '), @"(?<=[a-z])(?=[A-Z])", " ");
        return Regex.Replace(name, @"\s+", " ").Trim();
    }

    // "CNOU_Nomad_Teach" → "CNOU Nomad Teach".
    public static string ShipLabel(string entity) => entity.Replace('_', ' ').Trim();
}

// Follows Game.log as the game writes it. The file is replaced on every game start (the old one is moved to
// logbackups), so a new @session line, not only a shorter file, starts reading from the top again.
public sealed class GameLogReader(string path)
{
    private const int HeaderBytes = 64 * 1024;
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);
    public string Path { get; } = path;
    public string SessionId { get; private set; } = "";
    public long Offset { get; private set; }

    public void Resume(string sessionId, long offset) => (SessionId, Offset) = (sessionId ?? "", Math.Max(0, offset));

    // The complete lines written since the last call, at most maxBytes of them. A line the game is still writing
    // is left for the next call. Empty when the file does not exist yet.
    public IReadOnlyList<string> ReadNew(int maxBytes = 8 * 1024 * 1024)
    {
        if (!File.Exists(Path)) return [];
        using var stream = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var length = stream.Length;
        var header = HeaderSession(stream);
        // The session line is among the first lines; until it is written the file is not worth reading.
        if (header.Length == 0) return [];
        if (!header.Equals(SessionId, StringComparison.OrdinalIgnoreCase) || length < Offset)
        {
            SessionId = header;
            Offset = 0;
        }
        if (Offset >= length) return [];

        stream.Position = Offset;
        var buffer = new byte[(int)Math.Min(maxBytes, length - Offset)];
        var read = 0;
        while (read < buffer.Length)
        {
            var count = stream.Read(buffer, read, buffer.Length - read);
            if (count == 0) break;
            read += count;
        }
        var end = Array.LastIndexOf(buffer, (byte)'\n', Math.Max(0, read - 1));
        if (end < 0)
        {
            // One line longer than the whole chunk: skip it rather than stall on it.
            if (read == maxBytes) Offset += read;
            return [];
        }
        Offset += end + 1;
        // A chunk always ends on a line break, so a UTF-8 character is never cut in two; a bad byte becomes U+FFFD.
        var text = Utf8.GetString(buffer, 0, end + 1);
        return text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(x => x.TrimEnd('\r')).Where(x => x.Length > 0).ToList();
    }

    private static string HeaderSession(FileStream stream)
    {
        stream.Position = 0;
        var buffer = new byte[(int)Math.Min(HeaderBytes, stream.Length)];
        var read = stream.Read(buffer, 0, buffer.Length);
        var match = Regex.Match(Utf8.GetString(buffer, 0, read), @"@session:\s*'([0-9a-fA-F-]{16,})'");
        return match.Success ? match.Groups[1].Value.ToLowerInvariant() : "";
    }

    // LIVE\Game.log next to the screenshot folder (LIVE\screenshots), or "" when it cannot be worked out.
    public static string Locate(string screenshotFolder)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(screenshotFolder)) return "";
            var live = Directory.GetParent(screenshotFolder.TrimEnd('\\', '/'));
            return live is null ? "" : System.IO.Path.Combine(live.FullName, "Game.log");
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException) { return ""; }
    }
}

// The game names a traded commodity by GUID only. commodities.json, made by tools\update-commodities.py from the
// Star Citizen Wiki's extraction of the game files, gives the names.
public sealed class CommodityTable
{
    private readonly Dictionary<string, string> _names;

    private CommodityTable(Dictionary<string, string> names) => _names = names;

    public static CommodityTable Load(string appDirectory)
    {
        try
        {
            var rows = JsonSerializer.Deserialize<List<Row>>(File.ReadAllText(System.IO.Path.Combine(appDirectory, "commodities.json")), JsonDefaults.Options()) ?? [];
            return new(rows.Where(x => x.Guid.Length > 0 && x.Name.Length > 0)
                .GroupBy(x => x.Guid.ToLowerInvariant()).ToDictionary(x => x.Key, x => x.First().Name));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return new([]); }
    }

    public static CommodityTable From(IReadOnlyDictionary<string, string> names) =>
        new(names.ToDictionary(x => x.Key.ToLowerInvariant(), x => x.Value));

    public string? Name(string guid) => _names.GetValueOrDefault(guid.ToLowerInvariant());

    private sealed record Row(string Guid, string Name);
}
