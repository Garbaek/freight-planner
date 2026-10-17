package lan.asta.freightcopilot

import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.content.res.ColorStateList
import android.graphics.Paint
import android.graphics.Typeface
import android.graphics.drawable.ColorDrawable
import android.graphics.drawable.GradientDrawable
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.util.Log
import android.view.View
import android.view.WindowManager
import android.widget.Button
import android.widget.CheckBox
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Spinner
import android.widget.ArrayAdapter
import android.widget.TextView
import com.google.zxing.integration.android.IntentIntegrator
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

private const val REFERRAL_CODE = "STAR-5D5C-JG6P"

class MainActivity : Activity() {
    private lateinit var accountPanel: ScrollView
    private lateinit var cockpitPanel: LinearLayout
    private lateinit var server: EditText
    private lateinit var displayName: EditText
    private lateinit var email: EditText
    private lateinit var password: EditText
    private lateinit var status: TextView
    private lateinit var submit: Button
    private lateinit var switchMode: Button
    private lateinit var signOut: Button
    private lateinit var resendVerification: Button
    private lateinit var shareUsage: CheckBox
    private lateinit var pairingPanel: LinearLayout
    private lateinit var pairingCode: EditText
    private lateinit var pairPcButton: Button
    private lateinit var relinkPcButton: Button
    private lateinit var pairingStatus: TextView
    private lateinit var planTitle: TextView
    private lateinit var planSummary: TextView
    private lateinit var planEmpty: TextView
    private lateinit var planStops: LinearLayout
    private lateinit var vault: SessionVault
    private lateinit var palette: Palette
    private lateinit var painter: ThemePainter
    private var launchPingSent = false
    private var demoMode = false
    @Volatile private var planPolling = false
    @Volatile private var planPollingGeneration = 0L
    private var lastPlanRevision = -1L
    private var lastAppliedTradeStateRevision = -1L
    private var activePlan: MobilePlan? = null
    private var activePlanIdentity = ""
    private val collapsedStops = mutableSetOf<Int>()
    private val collapsedSections = mutableSetOf<String>()
    private val clock = Handler(Looper.getMainLooper())
    private var clockTick: Runnable? = null
    private var demoTrade = false

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        vault = SessionVault(this)
        palette = Themes.byId(vault.themeId())
        painter = ThemePainter(palette, resources.displayMetrics.density)
        setContentView(R.layout.activity_main)
        window.setBackgroundDrawable(ColorDrawable(palette.window))
        painter.applyTo(findViewById(android.R.id.content))
        enterImmersiveMode()
        bindViews()
        server.setText(vault.serverUrl())
        wireActions()
        shareUsage.isChecked = vault.shareAnonymousUsage()
        shareUsage.setOnCheckedChangeListener { _, checked ->
            vault.setShareAnonymousUsage(checked)
            if (checked) sendAnonymousLaunch()
        }
        sendAnonymousLaunch()
        showSessionOrForm()
        // A theme change reloads the screen; the demo comes back where it was.
        if (savedInstanceState?.getBoolean("demo_mode") == true && vault.displayName().isNullOrBlank()) {
            demoMode = true
            openCockpit()
            if (savedInstanceState.getBoolean("demo_trade")) {
                demoTrade = true
                renderPlan(demoTradePlan())
            }
        }
    }

    override fun onSaveInstanceState(outState: Bundle) {
        super.onSaveInstanceState(outState)
        outState.putBoolean("demo_mode", demoMode)
        outState.putBoolean("demo_trade", demoTrade)
    }

    override fun onDestroy() {
        stopPlanPolling()
        stopRunClock()
        super.onDestroy()
    }

    private fun chooseTheme() {
        val labels = Themes.all.map { theme ->
            val tier = if (theme.supporter) "SUPPORTER THEME · FREE WHILE TESTING" else "STANDARD"
            "${theme.name.uppercase()}\n${theme.blurb}\n$tier"
        }.toTypedArray()
        AlertDialog.Builder(this)
            .setTitle("Display theme")
            .setSingleChoiceItems(labels, Themes.all.indexOf(palette)) { dialog, which ->
                dialog.dismiss()
                val chosen = Themes.all[which]
                if (chosen.id != palette.id) {
                    vault.setThemeId(chosen.id)
                    recreate()
                }
            }
            .setNegativeButton("Close", null)
            .show()
    }

    override fun onResume() {
        super.onResume()
        enterImmersiveMode()
        // Brings a trade run's clock back after the tablet was asleep.
        activePlan?.let(::renderPlan)
    }

    override fun onPause() {
        super.onPause()
        stopRunClock()
    }

    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if (hasFocus) enterImmersiveMode()
    }

    @Suppress("DEPRECATION")
    private fun enterImmersiveMode() {
        window.addFlags(
            WindowManager.LayoutParams.FLAG_FULLSCREEN or
                WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON
        )
        window.decorView.systemUiVisibility =
            View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY or
            View.SYSTEM_UI_FLAG_FULLSCREEN or
            View.SYSTEM_UI_FLAG_HIDE_NAVIGATION or
            View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN or
            View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION or
            View.SYSTEM_UI_FLAG_LAYOUT_STABLE
    }

    private fun bindViews() {
        accountPanel = findViewById(R.id.accountPanel)
        cockpitPanel = findViewById(R.id.cockpitPanel)
        server = findViewById(R.id.serverUrl)
        displayName = findViewById(R.id.displayName)
        email = findViewById(R.id.email)
        password = findViewById(R.id.password)
        status = findViewById(R.id.status)
        submit = findViewById(R.id.submit)
        switchMode = findViewById(R.id.switchMode)
        signOut = findViewById(R.id.signOut)
        resendVerification = findViewById(R.id.resendVerification)
        shareUsage = findViewById(R.id.shareUsage)
        pairingPanel = findViewById(R.id.pairingPanel)
        pairingCode = findViewById(R.id.pairingCode)
        pairPcButton = findViewById(R.id.pairPc)
        relinkPcButton = findViewById(R.id.relinkPc)
        pairingStatus = findViewById(R.id.pairingStatus)
        planTitle = findViewById(R.id.planTitle)
        planSummary = findViewById(R.id.planSummary)
        planEmpty = findViewById(R.id.planEmpty)
        planStops = findViewById(R.id.planStops)
    }

    private fun wireActions() {
        submit.setOnClickListener { authenticate() }
        switchMode.setOnClickListener { openRegistrationPage() }
        findViewById<TextView>(R.id.referral).setOnClickListener { openReferralPage() }
        signOut.setOnClickListener { signOut() }
        findViewById<Button>(R.id.demoMode).setOnClickListener {
            demoMode = true
            demoTrade = false
            openCockpit()
        }
        // The demo has two screens; tapping the title switches between the flight plan and a trade run.
        planTitle.setOnClickListener {
            if (!demoMode) return@setOnClickListener
            demoTrade = !demoTrade
            if (demoTrade) vault.forgetRun("trade_demo")
            renderPlan(if (demoTrade) demoTradePlan() else demoPlan())
        }
        findViewById<Button>(R.id.leaveCockpit).setOnClickListener {
            if (vault.displayName().isNullOrBlank()) {
                demoMode = false
                stopPlanPolling()
                cockpitPanel.visibility = View.GONE
                accountPanel.visibility = View.VISIBLE
                showSessionOrForm()
            } else {
                AlertDialog.Builder(this)
                    .setTitle("Crew account")
                    .setMessage("Signed in as ${vault.displayName()} (${vault.email()}).")
                    .setPositiveButton("Sign out") { _, _ -> signOut() }
                    .setNegativeButton("Return", null)
                    .show()
            }
        }
        pairPcButton.setOnClickListener { pairWithPc() }
        relinkPcButton.setOnClickListener { relinkPc() }
        resendVerification.setOnClickListener { resendVerificationEmail() }
        findViewById<Button>(R.id.scanQrLogin).setOnClickListener { scanPcQrCode() }
        findViewById<Button>(R.id.scanQrPair).setOnClickListener { scanPcQrCode() }
        findViewById<Button>(R.id.chooseTheme).setOnClickListener { chooseTheme() }
        findViewById<Button>(R.id.chooseThemeCockpit).setOnClickListener { chooseTheme() }
    }

    private fun scanPcQrCode() {
        IntentIntegrator(this)
            .setDesiredBarcodeFormats(IntentIntegrator.QR_CODE)
            .setPrompt("Point the camera at the QR code shown by Pair phone in the Windows client")
            .setBeepEnabled(false)
            .setOrientationLocked(true)
            .initiateScan()
    }

    @Deprecated("Deprecated in Java")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        val scan = IntentIntegrator.parseActivityResult(requestCode, resultCode, data)
        if (scan == null) {
            super.onActivityResult(requestCode, resultCode, data)
            return
        }
        scan.contents?.let(::linkFromQr)
    }

    private fun linkFromQr(contents: String) {
        val uri = runCatching { Uri.parse(contents) }.getOrNull()
        val serverUrl = uri?.getQueryParameter("server").orEmpty()
        val token = uri?.getQueryParameter("token").orEmpty()
        if (uri?.scheme != "freightplanner" || uri.host != "link" || serverUrl.isBlank() || token.isBlank()) {
            showLinkMessage("LINK ERROR // THAT IS NOT A FREIGHT PLANNER PAIRING CODE", error = true)
            return
        }
        showLinkMessage("ESTABLISHING ENCRYPTED TELEMETRY LINK…", error = false)
        Thread {
            runCatching { ApiClient(serverUrl).linkWithQr(token) }
                .onSuccess { (session, device) -> runOnUiThread {
                    stopPlanPolling()
                    vault.save(serverUrl, session)
                    vault.savePairedDevice(device.sessionId, device.deviceName)
                    server.setText(serverUrl)
                    password.text.clear()
                    demoMode = false
                    openCockpit()
                } }
                .onFailure { error -> runOnUiThread {
                    showLinkMessage("LINK ERROR // ${(error.message ?: "PAIRING FAILED").uppercase()}", error = true)
                } }
        }.start()
    }

    // The scanner is reachable from both the sign-in form and the cockpit's pairing bar.
    private fun showLinkMessage(message: String, error: Boolean) {
        val color = if (error) palette.error else palette.highlight
        val target = if (cockpitPanel.visibility == View.VISIBLE) pairingStatus else status
        target.text = message
        target.setTextColor(color)
    }

    private fun resendVerificationEmail() {
        val mail = email.text.toString().trim()
        if (mail.isBlank()) {
            showError("Enter the account email first.")
            return
        }
        val serverUrl = server.text.toString().trim()
        resendVerification.isEnabled = false
        Thread {
            runCatching { ApiClient(serverUrl).resendVerification(mail) }
                .onSuccess { message -> runOnUiThread { resendVerification.isEnabled = true; showNotice(message) } }
                .onFailure { error -> runOnUiThread {
                    resendVerification.isEnabled = true
                    showError(error.message ?: "Request failed.")
                } }
        }.start()
    }

    private fun showNotice(message: String) {
        status.setTextColor(palette.accent)
        status.text = message.uppercase()
    }

    private fun showSignInMode() {
        displayName.visibility = View.GONE
        submit.text = "SIGN IN"
        switchMode.text = "CREATE ACCOUNT ON WEBSITE"
        status.text = "NEW ACCOUNTS USE PRIVATE ALTCHA VERIFICATION"
        status.setTextColor(palette.textMuted)
    }

    private fun openReferralPage() {
        getSystemService(android.content.ClipboardManager::class.java)
            ?.setPrimaryClip(android.content.ClipData.newPlainText("Referral code", REFERRAL_CODE))
        val uri = Uri.parse("https://robertsspaceindustries.com/enlist?referral=$REFERRAL_CODE")
        if (runCatching { startActivity(Intent(Intent.ACTION_VIEW, uri)) }.isFailure) {
            showNotice("REFERRAL CODE $REFERRAL_CODE COPIED")
        }
    }

    private fun openRegistrationPage() {
        val uri = runCatching {
            Uri.parse(server.text.toString().trim().trimEnd('/') + "/account").buildUpon().apply {
                email.text.toString().trim().takeIf(String::isNotBlank)?.let { appendQueryParameter("email", it) }
            }.build()
        }.getOrNull()
        if (uri == null || uri.scheme != "https") {
            showError("Use a valid HTTPS server endpoint first.")
            return
        }
        if (runCatching { startActivity(Intent(Intent.ACTION_VIEW, uri)) }.isFailure) {
            showError("No browser is available. Open $uri on another device.")
            return
        }
        resendVerification.visibility = View.VISIBLE
        showNotice("SECURE ACCOUNT PAGE OPENED // VERIFY EMAIL THEN SIGN IN HERE")
    }

    private fun authenticate() {
        val serverUrl = server.text.toString().trim()
        val mail = email.text.toString().trim()
        val secret = password.text.toString()
        if (mail.isBlank() || secret.isBlank()) {
            showError("Email and password are required.")
            return
        }
        setBusy(true)
        Thread {
            runCatching { ApiClient(serverUrl).login(mail, secret) }
                .onSuccess { session ->
                    vault.save(serverUrl, session)
                    runOnUiThread {
                        password.text.clear()
                        setBusy(false)
                        resendVerification.visibility = View.GONE
                        demoMode = false
                        openCockpit()
                    }
                }.onFailure { error -> runOnUiThread {
                    setBusy(false)
                    // 403 on sign-in means the password was right but the email link has not been opened yet.
                    if (error is ApiException && error.statusCode == 403) resendVerification.visibility = View.VISIBLE
                    showError(error.message ?: "Account request failed.")
                } }
        }.start()
    }

    private fun openCockpit() {
        enterImmersiveMode()
        accountPanel.visibility = View.GONE
        cockpitPanel.visibility = View.VISIBLE
        findViewById<TextView>(R.id.connectionStatus).apply {
            val pairedName = vault.pairedDeviceName()
            text = when {
                demoMode -> "● OFFLINE DISPLAY DEMO"
                pairedName != null -> "● TELEMETRY LINK // $pairedName"
                else -> "● ACCOUNT READY // LINK REQUIRED"
            }
            setTextColor(if (demoMode) palette.highlight else palette.accent)
        }
        pairingPanel.visibility = if (!demoMode && vault.pairedDeviceId() == null) View.VISIBLE else View.GONE
        relinkPcButton.visibility = if (demoMode) View.GONE else View.VISIBLE
        pairingStatus.text = "Choose Pair phone in the Windows client, then scan its QR code or enter the six-digit code."
        pairingStatus.setTextColor(palette.textSoft)
        when {
            demoMode -> renderPlan(demoPlan())
            vault.pairedDeviceId() != null -> startPlanPolling()
            else -> renderPlan(null)
        }
    }

    private fun pairWithPc() {
        val code = pairingCode.text.toString().trim()
        if (!code.matches(Regex("^[0-9]{6}$"))) {
            pairingStatus.text = "LINK ERROR // ENTER THE SIX-DIGIT PC CODE"
            pairingStatus.setTextColor(palette.error)
            return
        }
        pairPcButton.isEnabled = false
        pairingStatus.text = "ESTABLISHING ENCRYPTED TELEMETRY LINK…"
        pairingStatus.setTextColor(palette.highlight)
        Thread {
            runCatching { authorized { api, token -> api.pairPc(token, code) } }
                .onSuccess { device -> runOnUiThread {
                    vault.savePairedDevice(device.sessionId, device.deviceName)
                    pairingCode.text.clear()
                    pairPcButton.isEnabled = true
                    openCockpit()
                } }
                .onFailure { error -> runOnUiThread {
                    pairPcButton.isEnabled = true
                    pairingStatus.setTextColor(palette.error)
                    pairingStatus.text = "LINK ERROR // ${error.message ?: "PAIRING FAILED"}"
                } }
        }.start()
    }

    private fun relinkPc() {
        if (demoMode) return
        stopPlanPolling()
        vault.clearPairedDevice()
        lastPlanRevision = -1L
        renderPlan(null)
        pairingPanel.visibility = View.VISIBLE
        pairingCode.text.clear()
        pairingStatus.apply {
            text = "RESYNC READY // CHOOSE PAIR PHONE IN THE WINDOWS CLIENT, THEN SCAN ITS QR OR ENTER ITS CODE"
            setTextColor(palette.highlight)
        }
        findViewById<TextView>(R.id.connectionStatus).apply {
            text = "● ACCOUNT READY // NEW PC LINK REQUIRED"
            setTextColor(palette.accent)
        }
        planSummary.text = "ACCOUNT SESSION PRESERVED // ESTABLISH A NEW WINDOWS TELEMETRY LINK"
        pairingCode.requestFocus()
    }

    private fun stopPlanPolling() {
        planPolling = false
        planPollingGeneration++
    }

    private fun signOut() {
        stopPlanPolling()
        val refresh = vault.refreshToken()
        val url = vault.serverUrl()
        vault.clear()
        showSessionOrForm()
        if (refresh != null) Thread { runCatching { ApiClient(url).logout(refresh) } }.start()
    }

    private fun showSessionOrForm() {
        cockpitPanel.visibility = View.GONE
        accountPanel.visibility = View.VISIBLE
        val name = vault.displayName()
        if (!name.isNullOrBlank()) {
            demoMode = false
            openCockpit()
            return
        }
        showSignInMode()
        signOut.visibility = View.GONE
    }

    private fun startPlanPolling() {
        if (planPolling) return
        planPolling = true
        val generation = ++planPollingGeneration
        lastPlanRevision = -1L
        Thread {
            while (planPolling && generation == planPollingGeneration) {
                val sessionId = vault.pairedDeviceId() ?: break
                runCatching { authorized { api, token -> api.getPlan(token, sessionId) } }
                    .onSuccess { plan ->
                        if (plan == null) {
                            if (lastPlanRevision != 0L) runOnUiThread {
                                renderPlan(null)
                                planSummary.text = "LINK ACTIVE // WAITING FOR THE WINDOWS CLIENT TO PUBLISH A PLAN"
                            }
                            lastPlanRevision = 0L
                        } else if (plan.revision != lastPlanRevision) {
                            lastPlanRevision = plan.revision
                            runOnUiThread {
                                renderPlan(plan)
                                findViewById<TextView>(R.id.connectionStatus).apply {
                                    text = "● TELEMETRY LINK // ${vault.pairedDeviceName() ?: "PC"}"
                                    setTextColor(palette.accent)
                                }
                            }
                        }
                    }
                    .onFailure { error ->
                        Log.e("FreightCopilot", "Plan poll failed", error)
                        if (error is ApiException && error.statusCode == 404) {
                            stopPlanPolling()
                            vault.clearPairedDevice()
                            runOnUiThread {
                                pairingPanel.visibility = View.VISIBLE
                                findViewById<TextView>(R.id.connectionStatus).apply {
                                    text = "● ACCOUNT READY // LINK REQUIRED"
                                    setTextColor(palette.accent)
                                }
                                pairingStatus.text = "LINK EXPIRED // GENERATE A NEW PAIRING CODE"
                                pairingStatus.setTextColor(palette.error)
                                renderPlan(null)
                            }
                        } else {
                            runOnUiThread {
                                findViewById<TextView>(R.id.connectionStatus).apply {
                                    text = "● TELEMETRY SYNC ERROR"
                                    setTextColor(palette.error)
                                }
                                planSummary.text = "SYNC ERROR // ${(error.message ?: "PLAN REQUEST FAILED").uppercase()}"
                            }
                        }
                    }
                if (planPolling && generation == planPollingGeneration) runCatching { Thread.sleep(2_500) }
            }
            if (generation == planPollingGeneration) planPolling = false
        }.start()
    }

    private fun renderPlan(plan: MobilePlan?) {
        activePlan = plan
        stopRunClock()
        planStops.removeAllViews()
        if (plan == null || plan.stops.isEmpty()) {
            activePlanIdentity = ""
            planTitle.text = plan?.title ?: "NO ACTIVE FLIGHT PLAN"
            planSummary.text = (plan?.summary ?: "PAIR WITH THE WINDOWS CLIENT TO RECEIVE ROUTE TELEMETRY").uppercase()
            planEmpty.visibility = View.VISIBLE
            return
        }
        TradeRun.parse(plan.summary)?.let { trade ->
            renderTradeRun(plan, trade)
            return
        }

        val identitySource = buildString {
            append(plan.title).append('|').append(plan.summary)
            plan.stops.forEach { stop ->
                append('|').append(stop.location)
                stop.deliveries.forEach { append("|D:").append(it) }
                stop.pickups.forEach { append("|P:").append(it) }
                stop.packing.forEach { append("|K:").append(it) }
            }
        }
        val planIdentity = Integer.toUnsignedString(identitySource.hashCode(), 16)
        if (planIdentity != activePlanIdentity) {
            activePlanIdentity = planIdentity
            collapsedStops.clear()
            collapsedStops.addAll(plan.stops.indices.filter { it != plan.currentStopIndex })
            collapsedSections.clear()
        }
        val checkedItems = vault.checkedPlanItems(planIdentity)

        planTitle.text = plan.title.uppercase()
        planSummary.text = plan.summary.uppercase()
        planEmpty.visibility = View.GONE

        plan.stops.forEachIndexed { index, stop ->
            val current = index == plan.currentStopIndex
            val stopKeys = checklistKeys(index, stop)
            val stopMarker = checklistKey(index, "S", 0)
            val stopDone = checkedItems.contains(stopMarker) || (stopKeys.isNotEmpty() && stopKeys.all(checkedItems::contains))
            val card = LinearLayout(this).apply {
                orientation = LinearLayout.VERTICAL
                setPadding(dp(16), dp(12), dp(16), dp(16))
                background = GradientDrawable().apply {
                    cornerRadius = dp(palette.corner).toFloat()
                    setColor(if (current) palette.cardCurrent else palette.card)
                    setStroke(dp(if (current) 2 else 1), if (current) palette.accent else palette.panelStroke)
                }
                layoutParams = LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT).apply {
                    bottomMargin = dp(8)
                }
            }

            val header = LinearLayout(this).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = android.view.Gravity.CENTER_VERTICAL
                setPadding(dp(4), dp(2), dp(4), dp(if (collapsedStops.contains(index)) 2 else 10))
                layoutParams = LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT)
            }
            val stopCheck = CheckBox(this).apply {
                buttonTintList = ColorStateList.valueOf(palette.accent)
                text = if (stopDone) "STOP ${stop.number.toString().padStart(2, '0')} COMPLETE" else
                    if (current) "CURRENT STOP" else "STOP ${stop.number.toString().padStart(2, '0')}"
                textSize = 11f
                setTextColor(if (stopDone) palette.success else if (current) palette.accent else palette.textMuted)
                typeface = Typeface.create("monospace", Typeface.BOLD)
                isChecked = stopDone
                layoutParams = LinearLayout.LayoutParams(dp(250), LinearLayout.LayoutParams.WRAP_CONTENT)
                setOnCheckedChangeListener { _, done ->
                    if (done) {
                        checkedItems.add(stopMarker)
                        checkedItems.addAll(stopKeys)
                    } else {
                        checkedItems.remove(stopMarker)
                        stopKeys.forEach(checkedItems::remove)
                    }
                    vault.saveCheckedPlanItems(planIdentity, checkedItems)
                    if (done) collapsedStops.add(index) else collapsedStops.remove(index)
                    syncChecklistUpdate(plan, index, "S", 0, done, "Stop ${stop.number} ${if (done) "complete" else "reopened"}")
                    renderPlan(plan)
                }
            }
            header.addView(stopCheck)
            header.addView(planText(stop.location.uppercase(), 20f, palette.headline, true, 2).apply {
                layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f).apply {
                    marginStart = dp(14)
                }
            })
            header.addView(Button(this).apply {
                text = if (collapsedStops.contains(index)) "OPEN  ▾" else "FOLD  ▴"
                textSize = 10f
                setTextColor(palette.textSoft)
                typeface = Typeface.create("monospace", Typeface.BOLD)
                background = painter.outlineButton()
                stateListAnimator = null
                layoutParams = LinearLayout.LayoutParams(dp(112), dp(40))
                setOnClickListener {
                    if (!collapsedStops.add(index)) collapsedStops.remove(index)
                    renderPlan(plan)
                }
            })
            card.addView(header)

            if (collapsedStops.contains(index)) {
                planStops.addView(card)
                return@forEachIndexed
            }

            card.addView(View(this).apply {
                setBackgroundColor(if (current) palette.dividerCurrent else palette.divider)
                layoutParams = LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, dp(1)).apply {
                    bottomMargin = dp(10)
                }
            })

            val operations = LinearLayout(this).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = android.view.Gravity.TOP
                layoutParams = LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT)
            }
            val actions = listOf(
                ChecklistSection("D", "DROP OFF", stop.deliveries, palette.highlight),
                ChecklistSection("P", "PICK UP", stop.pickups, palette.accent),
                ChecklistSection("K", "PACKING ORDER", stop.packing, palette.packing)
            ).filter { it.items.isNotEmpty() }
            if (actions.isEmpty()) {
                operations.addView(planText("NO CARGO ACTIONS AT THIS STOP", 13f, palette.textDim, false, 8))
            } else {
                actions.forEachIndexed { actionIndex, action ->
                    addChecklistSection(operations, plan, planIdentity, checkedItems, index, action, actionIndex > 0)
                }
            }
            card.addView(operations)
            planStops.addView(card)
        }
    }

    // The trade screen: what to buy and where to sell it, the clock, and the steps to tick while flying the run.
    // Each tick is kept here with its time and sent to the Windows app, which writes the run into its journal.
    private fun renderTradeRun(plan: MobilePlan, trade: TradeRun) {
        val identity = "trade_${trade.runId}"
        activePlanIdentity = identity
        // A new plan revision is Windows' acknowledged checklist state. Replacing rather than merging also
        // carries an untick made in the Windows monitor back to the tablet. A same-revision local redraw keeps
        // the tablet tick that is still on its way to Windows.
        if (plan.checkedAtUnixMs != null && plan.revision != lastAppliedTradeStateRevision) {
            vault.saveStepTimes(identity, plan.checkedAtUnixMs)
            lastAppliedTradeStateRevision = plan.revision
        }
        val started = vault.runStart(identity)
        val times = vault.stepTimes(identity)
        val done = times.keys.toSet()
        val order = trade.milestones(done)

        planTitle.text = "TRADE RUN"
        planSummary.text = ("${trade.ship}  //  PRICES: ${trade.source}  //  CONFIDENCE: ${trade.confidence}" +
            if (demoMode) "  //  TAP THE TITLE FOR THE FLIGHT PLAN" else "").uppercase()
        planEmpty.visibility = View.GONE

        val cards = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            isBaselineAligned = false
            layoutParams = LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT).apply {
                bottomMargin = dp(8)
            }
        }
        val shownBuyScu = if (trade.boughtScu > 0) trade.boughtScu else trade.scu
        val shownBuyPrice = trade.actualBuy ?: trade.buy
        cards.addView(tradeCard(if (trade.boughtScu > 0) "PURCHASED" else "BUY", palette.accent, "$shownBuyScu SCU ${trade.commodity}".uppercase(), listOfNotNull(
            "AT ${trade.from.uppercase()}",
            trade.fromDetail.takeIf { it.isNotEmpty() }?.uppercase(),
            "${money(shownBuyPrice)} aUEC / SCU   //   OUTLAY ${money(shownBuyScu * shownBuyPrice)} aUEC",
            "CRATES   ${trade.crates.uppercase()}"
        ), addStartMargin = false))
        cards.addView(tradeCard("HAUL TO AND SELL AT", palette.highlight, trade.to.uppercase(), listOfNotNull(
            trade.toDetail.takeIf { it.isNotEmpty() }?.uppercase(),
            "${money(trade.sell)} aUEC / SCU   //   SALE ${money(trade.sale)} aUEC",
            "PLANNED PROFIT ${money(trade.profit)} aUEC" + (trade.distance?.let { "   //   ${money(it)} GM" } ?: "")
        ), addStartMargin = true))
        planStops.addView(cards)

        val totals = TextView(this).apply {
            textSize = 19f
            setTextColor(palette.headline)
            typeface = Typeface.create("monospace", Typeface.BOLD)
            setPadding(dp(16), dp(14), dp(16), dp(14))
            background = GradientDrawable().apply {
                cornerRadius = dp(palette.corner).toFloat()
                setColor(palette.cardCurrent)
                setStroke(dp(2), palette.accent)
            }
            layoutParams = LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT).apply {
                bottomMargin = dp(8)
            }
        }
        planStops.addView(totals)

        val list = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(16), dp(8), dp(16), dp(10))
            background = GradientDrawable().apply {
                cornerRadius = dp(palette.corner).toFloat()
                setColor(palette.card)
                setStroke(dp(1), palette.panelStroke)
            }
            layoutParams = LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT)
        }
        list.addView(planText("STARTED ${clockTime(started)}   //   TICK EACH STEP AS YOU FINISH IT", 11f, palette.textMuted, true, 4))
        trade.steps.forEach { step ->
            val time = times[step.id]
            // The other way of loading was used, so this box is only there to switch to.
            val otherWayUsed = time == null && step.alternative.isNotEmpty() &&
                trade.steps.any { it.alternative == step.alternative && it.id in done }
            val row = LinearLayout(this).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = android.view.Gravity.CENTER_VERTICAL
                layoutParams = LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT)
            }
            row.addView(CheckBox(this).apply {
                buttonTintList = ColorStateList.valueOf(palette.accent)
                text = step.label.uppercase()
                textSize = 17f
                typeface = Typeface.create(palette.sansFamily, Typeface.BOLD)
                setTextColor(when {
                    time != null -> palette.success
                    otherWayUsed -> palette.textDim
                    else -> palette.textCard
                })
                setPadding(dp(6), dp(12), 0, dp(12))
                isChecked = time != null
                layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
                setOnCheckedChangeListener { _, checked ->
                    if (!demoMode && checked && step.id == "bought") {
                        showTradePurchaseDialog(plan, trade)
                        return@setOnCheckedChangeListener
                    }
                    if (!demoMode && checked && step.id == "sold") {
                        showTradeSaleDialog(plan, trade)
                        return@setOnCheckedChangeListener
                    }
                    val latest = vault.stepTimes(identity)
                    if (checked) {
                        // Cargo is loaded one way or the other, not both.
                        if (step.alternative.isNotEmpty()) trade.steps.filter { it.alternative == step.alternative }.forEach { latest.remove(it.id) }
                        latest[step.id] = System.currentTimeMillis()
                    } else latest.remove(step.id)
                    vault.saveStepTimes(identity, latest)
                    val place = step.key.split('|')
                    val stopIndex = place.getOrNull(0)?.toIntOrNull()
                    val itemIndex = place.getOrNull(2)?.toIntOrNull()
                    if (!demoMode && place.size == 3 && stopIndex != null && itemIndex != null)
                        syncChecklistUpdate(plan, stopIndex, place[1], itemIndex, checked, step.label)
                    renderPlan(plan)
                }
            })
            row.addView(TextView(this).apply {
                // The time of the tick, and how long the step took since the one before it.
                text = if (time == null) "" else {
                    val index = order.indexOfFirst { it.id == step.id }
                    val before = order.take(maxOf(index, 0)).lastOrNull { it.id in done }?.let { times[it.id] } ?: started
                    "${clockTime(time)}   +${span(time - before)}"
                }
                textSize = 14f
                setTextColor(palette.success)
                typeface = Typeface.create("monospace", Typeface.BOLD)
                gravity = android.view.Gravity.END
                setPadding(dp(12), 0, dp(6), 0)
                layoutParams = LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT)
            })
            list.addView(row)
        }
        planStops.addView(list)
        startRunClock(totals, trade, started, times["sold"])
    }

    private fun tradeCard(heading: String, accent: Int, headline: String, lines: List<String>, addStartMargin: Boolean): LinearLayout =
        LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(16), dp(12), dp(16), dp(14))
            background = GradientDrawable().apply {
                cornerRadius = dp(palette.corner).toFloat()
                setColor(palette.card)
                setStroke(dp(1), palette.panelStroke)
            }
            layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.MATCH_PARENT, 1f).apply {
                if (addStartMargin) marginStart = dp(10)
            }
            addView(planText(heading, 11f, accent, true, 0))
            addView(planText(headline, 24f, palette.headline, true, 4))
            lines.forEach { addView(planText(it, 15f, palette.textCard, false, 6)) }
        }

    // Time spent and what the planned profit comes to per hour and per minute of it. The tablet only knows the
    // prices the run was planned with, so the figures say so; what was really paid and got is in the PC's journal.
    // While the run is still being flown the rate is what it would be if the cargo were sold this second.
    private fun runTotals(trade: TradeRun, started: Long, soldAt: Long?): String {
        val elapsed = maxOf(0L, (soldAt ?: System.currentTimeMillis()) - started)
        val hours = elapsed / 3_600_000.0
        val rate = if (elapsed < 60_000L) "RATE AFTER THE FIRST MINUTE"
            else "${money(trade.profit / hours)} aUEC / H   //   ${money(trade.profit / (hours * 60))} aUEC / MIN"
        val actualProfit = trade.realizedRevenue - trade.boughtScu * (trade.actualBuy ?: trade.buy)
        return if (soldAt != null) "RUN COMPLETE   ${span(elapsed)}   //   ACTUAL GROSS PROFIT ${money(actualProfit)} aUEC\n$rate"
            else if (trade.soldScu > 0) "TIME SPENT   ${span(elapsed)}   //   ${trade.soldScu} SOLD   //   ${trade.remainingScu} SCU REMAINING\nREALIZED REVENUE ${money(trade.realizedRevenue)} aUEC"
            else "TIME SPENT   ${span(elapsed)}\nIF SOLD AS PLANNED   $rate"
    }

    private fun startRunClock(view: TextView, trade: TradeRun, started: Long, soldAt: Long?) {
        stopRunClock()
        view.text = runTotals(trade, started, soldAt)
        if (soldAt != null) return
        val tick = object : Runnable {
            override fun run() {
                view.text = runTotals(trade, started, null)
                clock.postDelayed(this, 1_000)
            }
        }
        clockTick = tick
        clock.postDelayed(tick, 1_000)
    }

    private fun stopRunClock() {
        clockTick?.let(clock::removeCallbacks)
        clockTick = null
    }

    private fun money(value: Double): String = String.format(Locale.US, "%,.0f", value)

    private fun clockTime(millis: Long): String = SimpleDateFormat("HH:mm:ss", Locale.US).format(Date(millis))

    // "02:12", or "1:02:05" from an hour on.
    private fun span(millis: Long): String {
        val seconds = maxOf(0L, millis) / 1000
        return if (seconds >= 3600) String.format(Locale.US, "%d:%02d:%02d", seconds / 3600, seconds % 3600 / 60, seconds % 60)
            else String.format(Locale.US, "%02d:%02d", seconds / 60, seconds % 60)
    }

    private fun addChecklistSection(container: LinearLayout, plan: MobilePlan, planIdentity: String,
        checkedItems: MutableSet<String>, stopIndex: Int, section: ChecklistSection, addStartMargin: Boolean) {
        val sectionKey = "$stopIndex|${section.kind}"
        val itemKeys = section.items.indices.map { checklistKey(stopIndex, section.kind, it) }
        val completedCount = itemKeys.count(checkedItems::contains)
        val collapsed = sectionKey in collapsedSections
        val column = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(16), dp(8), dp(16), dp(12))
            background = GradientDrawable().apply {
                setColor(palette.sectionFill)
                setStroke(dp(1), palette.divider)
                cornerRadius = dp(palette.corner).toFloat()
            }
            layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f).apply {
                if (addStartMargin) marginStart = dp(10)
            }
        }
        column.addView(Button(this).apply {
            text = "${section.heading}    $completedCount/${section.items.size}    ${if (collapsed) "▾" else "▴"}"
            textSize = 11f
            gravity = android.view.Gravity.START or android.view.Gravity.CENTER_VERTICAL
            setPadding(dp(8), 0, dp(8), 0)
            setTextColor(section.accent)
            typeface = Typeface.create("monospace", Typeface.BOLD)
            background = painter.outlineButton()
            stateListAnimator = null
            layoutParams = LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, dp(38))
            setOnClickListener {
                if (!collapsedSections.add(sectionKey)) collapsedSections.remove(sectionKey)
                renderPlan(plan)
            }
        })
        if (!collapsed) section.items.forEachIndexed { itemIndex, item ->
            val itemKey = checklistKey(stopIndex, section.kind, itemIndex)
            column.addView(CheckBox(this).apply {
                buttonTintList = ColorStateList.valueOf(palette.accent)
                text = item
                textSize = 14f
                setTextColor(if (checkedItems.contains(itemKey)) palette.success else palette.textCard)
                typeface = Typeface.create(palette.sansFamily, Typeface.NORMAL)
                setLineSpacing(0f, 1.16f)
                setPadding(0, dp(7), 0, dp(3))
                isChecked = checkedItems.contains(itemKey)
                if (isChecked) paintFlags = paintFlags or Paint.STRIKE_THRU_TEXT_FLAG
                setOnCheckedChangeListener { _, done ->
                    if (done) checkedItems.add(itemKey) else checkedItems.remove(itemKey)
                    if (!done) checkedItems.remove(checklistKey(stopIndex, "S", 0))
                    if (done && itemKeys.all(checkedItems::contains)) collapsedSections.add(sectionKey)
                    else if (!done) collapsedSections.remove(sectionKey)
                    vault.saveCheckedPlanItems(planIdentity, checkedItems)
                    syncChecklistUpdate(plan, stopIndex, section.kind, itemIndex, done, item)
                    renderPlan(plan)
                }
            })
        }
        container.addView(column)
    }

    private fun checklistKey(stopIndex: Int, kind: String, itemIndex: Int) = "$stopIndex|$kind|$itemIndex"

    private fun checklistKeys(stopIndex: Int, stop: MobilePlanStop): List<String> = buildList {
        stop.deliveries.indices.forEach { add(checklistKey(stopIndex, "D", it)) }
        stop.pickups.indices.forEach { add(checklistKey(stopIndex, "P", it)) }
        stop.packing.indices.forEach { add(checklistKey(stopIndex, "K", it)) }
    }

    private fun showTradePurchaseDialog(plan: MobilePlan, trade: TradeRun) {
        val scu = EditText(this).apply { inputType = android.text.InputType.TYPE_CLASS_NUMBER; setText(trade.scu.toString()); hint = "Actual SCU" }
        val price = EditText(this).apply { inputType = android.text.InputType.TYPE_CLASS_NUMBER or android.text.InputType.TYPE_NUMBER_FLAG_DECIMAL; setText(String.format(Locale.US, "%.2f", trade.buy)); hint = "Actual price / SCU" }
        val body = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(24), dp(8), dp(24), 0); addView(scu); addView(price) }
        val dialog = AlertDialog.Builder(this).setTitle("Confirm actual purchase")
            .setMessage("Planned ${trade.scu} SCU at ${money(trade.buy)} aUEC/SCU. Enter what the terminal actually sold you.")
            .setView(body).setNegativeButton("Cancel") { _, _ -> renderPlan(plan) }.setPositiveButton("Confirm", null).create()
        dialog.setOnShowListener {
            dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener {
                val amount = scu.text.toString().toIntOrNull()
                val paid = price.text.toString().replace(',', '.').toDoubleOrNull()
                if (amount == null || amount !in 1..trade.scu || paid == null || paid <= 0) {
                    price.error = "Enter valid SCU and price"
                } else {
                    dialog.dismiss()
                    syncTradeActual(plan, "FCT2|${plan.revision}|B|$amount|$paid", "Actual purchase")
                }
            }
        }
        dialog.show()
    }

    private fun showTradeSaleDialog(plan: MobilePlan, trade: TradeRun) {
        if (trade.remainingScu <= 0 || trade.saleOptions.isEmpty()) { renderPlan(plan); return }
        val buyer = Spinner(this).apply { adapter = ArrayAdapter(this@MainActivity, android.R.layout.simple_spinner_dropdown_item, trade.saleOptions) }
        val scu = EditText(this).apply { inputType = android.text.InputType.TYPE_CLASS_NUMBER; setText(trade.remainingScu.toString()); hint = "SCU sold now" }
        val price = EditText(this).apply { inputType = android.text.InputType.TYPE_CLASS_NUMBER or android.text.InputType.TYPE_NUMBER_FLAG_DECIMAL; setText(String.format(Locale.US, "%.2f", trade.saleOptions.first().price)); hint = "Actual price / SCU" }
        buyer.setSelection(trade.saleOptions.indexOfFirst { it.name == trade.to.substringBefore(" —") }.coerceAtLeast(0))
        buyer.onItemSelectedListener = object : android.widget.AdapterView.OnItemSelectedListener {
            override fun onItemSelected(parent: android.widget.AdapterView<*>?, view: View?, position: Int, id: Long) { price.setText(String.format(Locale.US, "%.2f", trade.saleOptions[position].price)) }
            override fun onNothingSelected(parent: android.widget.AdapterView<*>?) {}
        }
        val body = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(24), dp(8), dp(24), 0); addView(buyer); addView(scu); addView(price) }
        val dialog = AlertDialog.Builder(this).setTitle("Record cargo sale")
            .setMessage("${trade.remainingScu} SCU remain. Record this transaction; sell the rest here or at another suggested buyer later.")
            .setView(body).setNegativeButton("Cancel") { _, _ -> renderPlan(plan) }.setPositiveButton("Record sale", null).create()
        dialog.setOnShowListener {
            dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener {
                val option = trade.saleOptions[buyer.selectedItemPosition]
                val amount = scu.text.toString().toIntOrNull()
                val received = price.text.toString().replace(',', '.').toDoubleOrNull()
                if (amount == null || amount !in 1..trade.remainingScu || received == null || received <= 0) {
                    price.error = "Enter valid SCU and price"
                } else {
                    dialog.dismiss()
                    syncTradeActual(plan, "FCT2|${plan.revision}|S|${option.terminalId}|$amount|$received", "Cargo sale")
                }
            }
        }
        dialog.show()
    }

    private fun syncTradeActual(plan: MobilePlan, payload: String, label: String) {
        val sessionId = vault.pairedDeviceId() ?: return
        planSummary.text = "$label is being confirmed by Windows…".uppercase()
        Thread {
            runCatching { authorized { api, token -> api.sendChecklistUpdate(token, sessionId, label, payload) } }
                .onFailure { error -> runOnUiThread { planSummary.text = "TRADE UPDATE NOT SYNCED // ${(error.message ?: "REQUEST FAILED").uppercase()}"; renderPlan(plan) } }
        }.start()
    }

    private fun syncChecklistUpdate(plan: MobilePlan, stopIndex: Int, kind: String, itemIndex: Int, done: Boolean, label: String) {
        val sessionId = vault.pairedDeviceId() ?: return
        val payload = "FC1|${plan.revision}|$stopIndex|$kind|$itemIndex|${if (done) 1 else 0}"
        Thread {
            runCatching { authorized { api, token -> api.sendChecklistUpdate(token, sessionId, label, payload) } }
                .onSuccess { runOnUiThread {
                    findViewById<TextView>(R.id.connectionStatus).apply {
                        text = "● TELEMETRY LINK // ${vault.pairedDeviceName() ?: "PC"} // CHECKLIST SYNCED"
                        setTextColor(palette.accent)
                    }
                } }
                .onFailure { error -> runOnUiThread {
                    findViewById<TextView>(R.id.connectionStatus).apply {
                        text = "● CHECKLIST SYNC ERROR"
                        setTextColor(palette.error)
                    }
                    planSummary.text = "CHECKLIST NOT SYNCED // ${(error.message ?: "REQUEST FAILED").uppercase()}"
                } }
        }.start()
    }

    private data class ChecklistSection(val kind: String, val heading: String, val items: List<String>, val accent: Int)

    private fun planText(textValue: String, size: Float, color: Int, bold: Boolean = false, topMargin: Int = 2): TextView =
        TextView(this).apply {
            text = textValue
            textSize = size
            setTextColor(color)
            typeface = Typeface.create(if (size <= 12f) "monospace" else palette.sansFamily, if (bold) Typeface.BOLD else Typeface.NORMAL)
            setLineSpacing(0f, if (size >= 14f) 1.16f else 1.08f)
            layoutParams = LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT).apply {
                this.topMargin = dp(topMargin)
            }
        }

    private fun demoPlan(): MobilePlan = MobilePlan(
        revision = 1,
        title = "CURRENT FLIGHT PLAN",
        summary = "C2 HERCULES  //  72 / 696 SCU  //  3 STOPS  //  ~18 MIN  //  TAP THE TITLE FOR A TRADE RUN",
        currentStopIndex = 1,
        currentStopCompleted = false,
        stops = listOf(
            MobilePlanStop(1, "Everus Harbor", 0, emptyList(), listOf("Medical supplies — 12 SCU"), listOf("Rear grid: medical supplies")),
            MobilePlanStop(2, "Area18 / Riker Memorial", 7, listOf("Medical supplies — 12 SCU"), listOf("Titanium — 60 SCU"), listOf("Center grid: titanium", "Keep forward lane clear")),
            MobilePlanStop(3, "Baijini Point", 5, listOf("Titanium — 60 SCU"), emptyList(), emptyList())
        )
    )

    // What the Windows app sends for a trade run: the steps as checklist items, the run itself as JSON in the summary.
    private fun demoTradePlan(): MobilePlan = MobilePlan(
        revision = 2,
        title = "TRADE RUN // 24 SCU COMPBOARD // PSS LAMBDA → LEVSKI",
        summary = """{"trade":1,"run":"demo","ship":"Consolidated Outland Nomad","commodity":"Compboard","scu":24,""" +
            """"crates":"12 × 2 SCU","buy":28114,"sell":34650,"from":"PSS Lambda — Nyx","to":"Levski — Nyx","fromDetail":"Admin - People's Service Station Lambda","toDetail":"","distance":62,""" +
            """"source":"Mine","confidence":"High","steps":[""" +
            """{"id":"bought","key":"0|P|0","label":"Bought commodities","alt":""},""" +
            """{"id":"auto","key":"0|P|1","label":"Auto loaded","alt":"loaded"},""" +
            """{"id":"warehouse","key":"0|P|2","label":"Warehouse pickup","alt":"loaded"},""" +
            """{"id":"packed","key":"0|K|0","label":"Packed","alt":""},""" +
            """{"id":"undocked","key":"0|K|1","label":"Undocked / left planetary pad","alt":""},""" +
            """{"id":"quantum","key":"1|K|0","label":"Quantum travel done","alt":""},""" +
            """{"id":"docked","key":"1|K|1","label":"Docked","alt":""},""" +
            """{"id":"unloaded","key":"1|D|0","label":"Unloaded","alt":""},""" +
            """{"id":"sold","key":"1|D|1","label":"Sold","alt":""}]}""",
        currentStopIndex = 0,
        currentStopCompleted = false,
        stops = listOf(
            MobilePlanStop(1, "PSS Lambda — Nyx", 0, emptyList(), listOf("Bought", "Auto loaded", "Warehouse pickup"), listOf("Packed", "Undocked / left planetary pad")),
            MobilePlanStop(2, "Levski — Nyx", 0, listOf("Unloaded", "Sold"), emptyList(), listOf("Quantum travel done", "Docked"))
        )
    )

    private fun <T> authorized(action: (ApiClient, String) -> T): T {
        val api = ApiClient(vault.serverUrl())
        val access = vault.accessToken() ?: throw ApiException("Sign in again to continue.", 401)
        try {
            return action(api, access)
        } catch (error: ApiException) {
            if (error.statusCode != 401) throw error
            val refresh = vault.refreshToken() ?: throw error
            val session = api.refresh(refresh)
            vault.save(vault.serverUrl(), session)
            return action(api, session.accessToken)
        }
    }

    private fun showError(message: String) {
        status.setTextColor(palette.error)
        status.text = "ACCESS ERROR // $message"
    }

    private fun setBusy(busy: Boolean) {
        submit.isEnabled = !busy
        switchMode.isEnabled = !busy
        if (busy) status.text = "AUTHENTICATING…"
    }

    private fun sendAnonymousLaunch() {
        if (launchPingSent || !vault.shareAnonymousUsage()) return
        launchPingSent = true
        val version = runCatching { packageManager.getPackageInfo(packageName, 0).versionName ?: "unknown" }.getOrDefault("unknown")
        Thread { runCatching { ApiClient(vault.serverUrl()).trackLaunch(version) } }.start()
    }

    private fun dp(value: Int): Int = (value * resources.displayMetrics.density).toInt()
}
