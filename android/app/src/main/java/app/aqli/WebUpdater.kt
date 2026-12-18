package app.aqli

import android.content.Context
import android.webkit.WebResourceResponse
import androidx.webkit.WebViewAssetLoader
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import org.json.JSONObject
import java.io.File
import java.io.FileInputStream
import java.net.HttpURLConnection
import java.net.URL
import java.security.MessageDigest

// تحديث صفحة التطبيق من داخله: ينزّل الملفات المتغيّرة من موقع النسخة التجريبية،
// ويتحقق من بصمة كل ملف، ثم يستبدل النسخة المحفوظة في الجهاز.
// لا يحتاج git ولا إعادة بناء APK لتغييرات الواجهة. تغييرات الكود الأصلي تحتاج APK جديداً.
object WebUpdate {
    // موقع الملفات التي يُحدَّث منها التطبيق
    const val BASE = "https://youtup66-bit.github.io/second-mind-app/"
    const val MANIFEST = "update.json"
    const val VERSION_FILE = "version.txt"
    const val FOLDER = "web"
}

// يخدم ملفات الصفحة: المحدَّث من الجهاز أولاً، وإلا النسخة المضمّنة في التطبيق
class WebFilesHandler(private val context: Context) : WebViewAssetLoader.PathHandler {

    override fun handle(path: String): WebResourceResponse? {
        val rel = path.ifEmpty { "index.html" }.let { if (it.endsWith("/")) it + "index.html" else it }
        if (rel.contains("..")) return null
        val mime = mimeOf(rel)
        val encoding = if (mime.startsWith("text/") || mime.contains("javascript") || mime.contains("json")) "UTF-8" else null
        return try {
            val local = File(File(context.filesDir, WebUpdate.FOLDER), rel)
            if (local.isFile) WebResourceResponse(mime, encoding, FileInputStream(local))
            else WebResourceResponse(mime, encoding, context.assets.open("app/$rel"))
        } catch (e: Exception) {
            null
        }
    }

    private fun mimeOf(name: String): String = when (name.substringAfterLast('.', "").lowercase()) {
        "html" -> "text/html"
        "js", "mjs" -> "application/javascript"
        "css" -> "text/css"
        "json", "webmanifest" -> "application/json"
        "svg" -> "image/svg+xml"
        "png" -> "image/png"
        "jpg", "jpeg" -> "image/jpeg"
        "woff2" -> "font/woff2"
        "woff" -> "font/woff"
        "ttf" -> "font/ttf"
        else -> "application/octet-stream"
    }
}

// نفّذ التحديث وأبلغ الصفحة بالتقدم عبر emit؛ ينتهي بـ onApplied لإعادة تحميل الصفحة
class WebUpdater(
    private val context: Context,
    private val emit: (JSONObject) -> Unit,
    private val onApplied: () -> Unit,
) {
    private val scope = CoroutineScope(Dispatchers.IO + SupervisorJob())
    private val root = File(context.filesDir, WebUpdate.FOLDER)

    // بعد تثبيت APK أحدث: الواجهة المضمّنة فيه أحدث من الواجهة المنزّلة سابقاً، فنحذف المنزّلة.
    // وإلا ظلت ملفاتها القديمة تُقدَّم على الجديدة (WebFilesHandler يقدّم المنزّل دائماً).
    fun dropStaleDownload() {
        val bundled = try {
            context.assets.open("app/${WebUpdate.VERSION_FILE}").bufferedReader().use { it.readText().trim() }.toIntOrNull()
        } catch (e: Exception) { null } ?: return
        if (!root.exists()) return
        val local = File(root, WebUpdate.VERSION_FILE)
        val downloaded = if (local.isFile) local.readText().trim().toIntOrNull() else null
        if (!local.isFile || (downloaded != null && downloaded < bundled)) root.deleteRecursively()
    }

    // الإصدار الحالي: المحدَّث إن وُجد، وإلا المضمّن في التطبيق
    fun currentVersion(): String = try {
        File(root, WebUpdate.VERSION_FILE).readText().trim()
    } catch (e: Exception) {
        try { context.assets.open("app/${WebUpdate.VERSION_FILE}").bufferedReader().readText().trim() } catch (e2: Exception) { "" }
    }

    // التحديث الضمني (A108): ينزَّل في الخلفية إلى مجلد انتظار، ويُطبَّق عند الفتح التالي للتطبيق
    private val staged = File(context.filesDir, "${WebUpdate.FOLDER}-staged")
    private val busy = java.util.concurrent.atomic.AtomicBoolean(false)
    private val prefs = context.getSharedPreferences("web-update", Context.MODE_PRIVATE)

    private fun stagedVersion(): String? = try {
        File(staged, WebUpdate.VERSION_FILE).takeIf { it.isFile }?.readText()?.trim()
    } catch (e: Exception) { null }

    // عند فتح التطبيق (قبل تحميل الصفحة): تحديث جاهز في الانتظار يحلّ محل الواجهة الحالية
    fun applyStaged() {
        val v = stagedVersion()
        if (v == null) { staged.deleteRecursively(); return }
        val cur = currentVersion().toLongOrNull()
        val next = v.toLongOrNull()
        if (next == null || (cur != null && next <= cur)) { staged.deleteRecursively(); return }
        root.deleteRecursively()
        if (staged.renameTo(root)) prefs.edit().putString("justUpdated", v).apply()
        else staged.deleteRecursively()
    }

    // رقم الإصدار الذي طُبّق عند هذا الفتح (مرة واحدة، لإظهار «تم التحديث»)
    fun takeJustUpdated(): String {
        val v = prefs.getString("justUpdated", "") ?: ""
        if (v.isNotEmpty()) prefs.edit().remove("justUpdated").apply()
        return v
    }

    fun run(serverOrigin: String? = null, silent: Boolean = false) {
        if (!busy.compareAndSet(false, true)) {
            if (!silent) this.emit(JSONObject().put("type", "error").put("message", "يجري تنزيل تحديث في الخلفية، أعد المحاولة بعد دقيقة"))
            return
        }
        val emit: (JSONObject) -> Unit = { ev -> this.emit(if (silent) ev.put("silent", true) else ev) }
        scope.launch {
            try {
                val origin = serverOrigin?.let(::normalizeServerOrigin)
                val manifestUrl = if (origin == null) WebUpdate.BASE + WebUpdate.MANIFEST else "$origin/api/web-updates/latest"
                val manifest = JSONObject(fetchText(manifestUrl))
                if (!manifest.optBoolean("ok", true)) throw IllegalStateException(manifest.optString("error", "تعذر قراءة نسخة الخادم"))
                val remote = manifest.getString("version")
                val remoteNumber = remote.toLongOrNull() ?: throw IllegalStateException("رقم إصدار التحديث غير صالح")
                val current = currentVersion()
                if (remote == current || (silent && remote == stagedVersion())) {
                    emit(JSONObject().put("type", if (remote == current) "uptodate" else "staged").put("version", remote))
                    return@launch
                }
                val currentNumber = current.toLongOrNull()
                if (currentNumber != null && remoteNumber < currentNumber) throw IllegalStateException("نسخة الخادم أقدم من النسخة المثبتة")
                val files = manifest.getJSONArray("files")
                val total = files.length()
                if (total !in 3..800) throw IllegalStateException("قائمة ملفات التحديث غير صالحة")
                val downloadBase = if (origin == null) WebUpdate.BASE else {
                    val base = manifest.optString("downloadBase", "")
                    if (!base.startsWith("/api/web-updates/releases/") || base.contains("..") || !base.endsWith("/")) {
                        throw IllegalStateException("رابط ملفات التحديث من الخادم غير صالح")
                    }
                    origin + base
                }
                emit(JSONObject().put("type", "start").put("total", total).put("version", remote))

                val tmp = File(context.filesDir, "${WebUpdate.FOLDER}-new")
                tmp.deleteRecursively()
                tmp.mkdirs()
                for (i in 0 until total) {
                    val item = files.getJSONObject(i)
                    val rel = item.getString("path")
                    if (!isSafeRelativePath(rel)) throw IllegalStateException("مسار غير صالح في التحديث")
                    val sha256 = item.getString("sha256")
                    if (!sha256.matches(Regex("[A-Fa-f0-9]{64}"))) throw IllegalStateException("بصمة ملف التحديث غير صالحة")
                    val target = File(tmp, rel)
                    target.parentFile?.mkdirs()
                    val basePath = if (origin == null) "" else manifest.getString("downloadBase")
                    val downloadUrl = if (origin == null) WebUpdate.BASE + rel else origin + basePath + rel
                    downloadVerified(downloadUrl, target, sha256)
                    if (!silent) emit(JSONObject().put("type", "progress").put("done", i + 1).put("total", total))
                }
                File(tmp, WebUpdate.VERSION_FILE).writeText(remote)
                if (silent) {
                    // لا نقاطع المستخدم: يبقى جاهزاً حتى الفتح التالي
                    staged.deleteRecursively()
                    if (!tmp.renameTo(staged)) throw IllegalStateException("تعذّر حفظ التحديث على الجهاز")
                    emit(JSONObject().put("type", "staged").put("version", remote))
                    return@launch
                }
                // تحديث يدوي يلغي أي تحديث ضمني في الانتظار
                staged.deleteRecursively()
                // استبدال النسخة القديمة بعد نجاح كل الملفات
                root.deleteRecursively()
                if (!tmp.renameTo(root)) throw IllegalStateException("تعذّر تثبيت التحديث على الجهاز")
                emit(JSONObject().put("type", "done").put("version", remote))
                onApplied()
            } catch (e: Throwable) {
                emit(JSONObject().put("type", "error").put("message", e.message ?: "تعذّر التحديث، تحقق من الإنترنت"))
            } finally {
                busy.set(false)
            }
        }
    }

    private fun normalizeServerOrigin(value: String): String {
        val uri = java.net.URI(value.trim().trimEnd('/'))
        if (uri.scheme != "https" || uri.host.isNullOrBlank() || uri.userInfo != null || uri.query != null || uri.fragment != null ||
            (uri.path != null && uri.path.isNotEmpty() && uri.path != "/")) {
            throw IllegalStateException("عنوان خادم التحديث يجب أن يكون HTTPS صالحاً")
        }
        return "https://${uri.rawAuthority}"
    }

    private fun isSafeRelativePath(value: String): Boolean {
        if (value.isBlank() || value.length > 240 || value.startsWith('/') || value.contains('\\') || value.contains('\u0000')) return false
        val parts = value.split('/')
        return parts.all { it.isNotEmpty() && it != "." && it != ".." && !it.startsWith('.') } &&
            (parts.size == 1 && value in setOf("index.html", "sw.js", "manifest.webmanifest") ||
                parts.size > 1 && parts[0] in setOf("js", "css", "icons", "assets", "fonts", "images", "models", "audio", "sounds"))
    }

    private fun fetchText(url: String): String {
        val conn = (URL(url).openConnection() as HttpURLConnection).apply {
            connectTimeout = 20_000
            readTimeout = 30_000
            instanceFollowRedirects = true
        }
        try {
            if (conn.responseCode !in 200..299) throw IllegalStateException("خادم التحديث أعاد ${conn.responseCode}")
            return conn.inputStream.bufferedReader().use { it.readText() }
        } finally {
            conn.disconnect()
        }
    }

    // ينزّل الملف ويتحقق من بصمته قبل حفظه
    private fun downloadVerified(url: String, target: File, expectedSha: String) {
        val conn = (URL(url).openConnection() as HttpURLConnection).apply {
            connectTimeout = 20_000
            readTimeout = 60_000
            instanceFollowRedirects = true
        }
        try {
            if (conn.responseCode !in 200..299) throw IllegalStateException("تعذّر تنزيل ${target.name}")
            val digest = MessageDigest.getInstance("SHA-256")
            conn.inputStream.use { input ->
                target.outputStream().use { out ->
                    val buf = ByteArray(64 * 1024)
                    while (true) {
                        val n = input.read(buf)
                        if (n < 0) break
                        out.write(buf, 0, n)
                        digest.update(buf, 0, n)
                    }
                }
            }
            val actual = digest.digest().joinToString("") { "%02x".format(it) }
            if (!actual.equals(expectedSha, ignoreCase = true)) {
                target.delete()
                throw IllegalStateException("بصمة الملف ${target.name} غير مطابقة")
            }
        } finally {
            conn.disconnect()
        }
    }
}
