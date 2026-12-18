package app.aqli

import android.Manifest
import android.annotation.SuppressLint
import android.content.Intent
import android.content.pm.PackageManager
import android.hardware.biometrics.BiometricManager
import android.hardware.biometrics.BiometricPrompt
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.CancellationSignal
import android.util.Base64
import android.webkit.JavascriptInterface
import android.webkit.ValueCallback
import android.webkit.WebChromeClient
import android.webkit.WebResourceRequest
import android.webkit.WebView
import android.webkit.WebViewClient
import androidx.activity.ComponentActivity
import androidx.activity.OnBackPressedCallback
import androidx.activity.result.contract.ActivityResultContracts
import androidx.webkit.WebViewAssetLoader
import org.json.JSONObject

// الغلاف: يفتح التطبيق (الموقع) داخل متصفح مدمج يملك أذوناته، ويتولى نافذة اختيار الصور والمشاركة
class MainActivity : ComponentActivity() {

    companion object {
        // رابط نسخة التجربة؛ يُغيَّر إلى الرابط الرسمي عند الحاجة
        // الصفحة مضمّنة في الـ APK نفسه (مجلد assets/app)، فتعمل دون إنترنت
        const val START_URL = "https://appassets.androidplatform.net/app/index.html"
        const val HOST = "appassets.androidplatform.net"
        // الروابط العامة (الدعوات) تُفتح داخل التطبيق أيضاً
        const val PUBLIC_HOST = "youtup66-bit.github.io"
        // البصمة (أو وجه/قزحية) مع رمز قفل الهاتف بديلاً؛ هذا الجمع مدعوم من أندرويد 11 (minSdk 30)
        const val UNLOCK_AUTH = BiometricManager.Authenticators.BIOMETRIC_WEAK or
            BiometricManager.Authenticators.DEVICE_CREDENTIAL
    }

    private lateinit var web: WebView
    private lateinit var apkUpdater: ApkUpdater
    private var filePathCallback: ValueCallback<Array<Uri>>? = null
    private var pendingShare: String? = null
    private val assets by lazy {
        WebViewAssetLoader.Builder().addPathHandler("/app/", WebFilesHandler(this)).build()
    }
    private val updater by lazy {
        WebUpdater(
            applicationContext,
            emit = { ev -> web.post { web.evaluateJavascript("window.__aqliApp && window.__aqliApp($ev)", null) } },
            onApplied = { web.post { web.loadUrl(START_URL) } },
        )
    }

    private val pickFiles = registerForActivityResult(ActivityResultContracts.GetMultipleContents()) { uris ->
        filePathCallback?.onReceiveValue(uris.toTypedArray())
        filePathCallback = null
    }

    // إشعار تقدم تنزيل النموذج يحتاج إذناً من أندرويد 13 فما بعد؛ التنزيل نفسه يعمل دونه
    private val askNotifications = registerForActivityResult(ActivityResultContracts.RequestPermission()) { }

    // تحديث الصفحة من داخل التطبيق: الإصدار الحالي، وبدء التحديث (الأحداث تصل إلى window.__aqliApp)
    inner class AppBridge {
        @JavascriptInterface
        fun version(): String = updater.currentVersion()

        @JavascriptInterface
        fun update() {
            updater.run()
        }

        @JavascriptInterface
        fun updateFromServer(serverOrigin: String) {
            updater.run(serverOrigin)
        }

        // التحديث الضمني: ينزّل في الخلفية دون مقاطعة، ويُطبَّق عند الفتح التالي
        @JavascriptInterface
        fun updateSilently() {
            updater.run(silent = true)
        }

        // الإصدار الذي طُبّق عند هذا الفتح (فارغ إن لم يحدث تحديث)
        @JavascriptInterface
        fun justUpdated(): String = updater.takeJustUpdated()

        @JavascriptInterface
        fun checkApkUpdate(serverOrigin: String) {
            apkUpdater.check(serverOrigin)
        }

        // الدخول بالبصمة: قفل محلي للتطبيق (الجلسة والبيانات محفوظة على الجهاز، فلا يحتاج إنترنت).
        // إن تعذّرت البصمة يقبل رمز قفل الهاتف (PIN أو النمط). النتيجة تصل إلى window.__aqliBio(id, ok, msg)
        @JavascriptInterface
        fun biometricAvailable(): Boolean =
            getSystemService(BiometricManager::class.java)?.canAuthenticate(UNLOCK_AUTH) == BiometricManager.BIOMETRIC_SUCCESS

        @JavascriptInterface
        fun biometricUnlock(id: String) {
            runOnUiThread { showUnlockPrompt(id) }
        }
    }

    private fun showUnlockPrompt(id: String) {
        val prompt = BiometricPrompt.Builder(this)
            .setTitle("الدخول إلى عقلي الثاني")
            .setSubtitle("المس مستشعر البصمة، أو استخدم رمز قفل الهاتف")
            .setAllowedAuthenticators(UNLOCK_AUTH)
            .build()
        prompt.authenticate(CancellationSignal(), mainExecutor, object : BiometricPrompt.AuthenticationCallback() {
            override fun onAuthenticationSucceeded(result: BiometricPrompt.AuthenticationResult) = sendUnlock(id, true, "")
            override fun onAuthenticationError(errorCode: Int, errString: CharSequence) = sendUnlock(id, false, errString.toString())
        })
    }

    private fun sendUnlock(id: String, ok: Boolean, message: String) {
        val js = "window.__aqliBio && window.__aqliBio(${JSONObject.quote(id)}, $ok, ${JSONObject.quote(message)})"
        web.post { web.evaluateJavascript(js, null) }
    }

    // جسر بسيط يقرأه التطبيق: هل توجد صورة مشاركة؟ ويأخذها مرة واحدة
    inner class ShareBridge {
        @JavascriptInterface
        fun hasShare(): Boolean = pendingShare != null

        @JavascriptInterface
        fun takeShare(): String? {
            val s = pendingShare
            pendingShare = null
            return s
        }
    }

    @SuppressLint("SetJavaScriptEnabled")
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        web = WebView(this)
        apkUpdater = ApkUpdater(this, web)
        setContentView(web)
        if (Build.VERSION.SDK_INT >= 33 &&
            checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
        ) askNotifications.launch(Manifest.permission.POST_NOTIFICATIONS)

        web.settings.apply {
            javaScriptEnabled = true
            domStorageEnabled = true
            databaseEnabled = true
            allowFileAccess = false
        }
        web.webViewClient = object : WebViewClient() {
            // ملفات الصفحة من أصول الـ APK
            override fun shouldInterceptRequest(view: WebView, request: WebResourceRequest): android.webkit.WebResourceResponse? =
                assets.shouldInterceptRequest(request.url)

            // الروابط الخارجية تُفتح في المتصفح الافتراضي، ويبقى التطبيق على موقعه
            override fun shouldOverrideUrlLoading(view: WebView, request: WebResourceRequest): Boolean {
                if (request.url.host == HOST || request.url.host == PUBLIC_HOST) return false
                startActivity(Intent(Intent.ACTION_VIEW, request.url))
                return true
            }
        }
        web.webChromeClient = object : WebChromeClient() {
            // نوافذ التأكيد (confirm) في الصفحة: نعرضها بنافذة أندرويد حتى لا يُعدّ الرد "لا" تلقائياً
            override fun onJsConfirm(view: WebView, url: String?, message: String?, result: android.webkit.JsResult): Boolean {
                android.app.AlertDialog.Builder(this@MainActivity)
                    .setMessage(message ?: "")
                    .setPositiveButton("موافق") { _, _ -> result.confirm() }
                    .setNegativeButton("إلغاء") { _, _ -> result.cancel() }
                    .setOnCancelListener { result.cancel() }
                    .show()
                return true
            }

            override fun onShowFileChooser(
                view: WebView,
                callback: ValueCallback<Array<Uri>>,
                params: FileChooserParams
            ): Boolean {
                filePathCallback?.onReceiveValue(null)
                filePathCallback = callback
                // نوع الملفات يأتي من خاصية accept في الصفحة: صور للمرفقات، وملفات النسخ الاحتياطي لها أنواعها
                val accepted = params.acceptTypes.map { it.trim() }.filter { it.isNotEmpty() }
                // نوع واحد واضح يُستعمل كما هو؛ وإلا تُعرض كل الملفات
                val mime = if (accepted.size == 1 && accepted[0].contains('/')) accepted[0] else "*/*"
                pickFiles.launch(mime)
                return true
            }
        }
        web.addJavascriptInterface(ShareBridge(), "Android")
        // الذكاء على الجهاز بالمحرك الأصلي (تنزيل النموذج والمحادثة)
        web.addJavascriptInterface(NativeAI(applicationContext, web), "AqliNative")
        // حفظ الملفات ومشاركتها (النسخ الاحتياطية والتقارير)
        web.addJavascriptInterface(FileBridge(this), "AqliFiles")
        // تحديث الصفحة من داخل التطبيق
        web.addJavascriptInterface(AppBridge(), "AqliApp")

        // الرجوع: من الشاشات الرئيسية (المحادثات والمساعد) يخرج من التطبيق مباشرة،
        // ومن أي شاشة فرعية (مثل نافذة المجموعات) يعود إلى المحادثات دون المرور بخطوات السجل
        onBackPressedDispatcher.addCallback(this, object : OnBackPressedCallback(true) {
            override fun handleOnBackPressed() {
                web.evaluateJavascript(
                    "(function(){var h=location.hash||'';var p=h.split('?')[0];var q=h.split('?')[1]||'';" +
                        "var root=(p===''||p==='#'||(p==='#/chats'&&!/view=groups/.test(q)&&!/tab=(sections|people)/.test(q)));" +
                        "return root?'root':'sub';})()"
                ) { r ->
                    if (r?.contains("root") == true) finish()
                    else web.evaluateJavascript("location.replace('#/chats')", null)
                }
            }
        })

        // تحديث ضمني نُزّل في المرة السابقة يُطبَّق الآن، قبل تحميل الصفحة
        updater.applyStaged()
        // واجهة APK الجديدة تتقدم على واجهة منزّلة أقدم منها
        updater.dropStaleDownload()
        handleIntent(intent)
        if (savedInstanceState != null) web.restoreState(savedInstanceState)
        else web.loadUrl(if (pendingShare != null) "$START_URL#/chats?share=1" else START_URL)
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        handleIntent(intent)
        if (pendingShare != null) web.loadUrl("$START_URL#/chats?share=1")
    }

    override fun onResume() {
        super.onResume()
        if (::apkUpdater.isInitialized) apkUpdater.resumePendingInstall()
    }

    override fun onSaveInstanceState(outState: Bundle) {
        super.onSaveInstanceState(outState)
        web.saveState(outState)
    }

    // صورة مشاركة: نحوّلها إلى رابط بيانات (base64) ليقرأه التطبيق
    private fun handleIntent(intent: Intent?) {
        if (intent?.action != Intent.ACTION_SEND) return
        val type = intent.type ?: return
        if (!type.startsWith("image/")) return
        @Suppress("DEPRECATION")
        val uri = intent.getParcelableExtra<Uri>(Intent.EXTRA_STREAM) ?: return
        val bytes = contentResolver.openInputStream(uri)?.use { it.readBytes() } ?: return
        pendingShare = "data:$type;base64," + Base64.encodeToString(bytes, Base64.NO_WRAP)
    }
}
