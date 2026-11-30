package app.notes.ai

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.net.Uri
import android.provider.OpenableColumns
import java.io.ByteArrayOutputStream
import java.util.zip.ZipInputStream

/**
 * ملف أرفقه المستخدم برسالته.
 * [bytes] المحتوى الأصلي (صورة أو PDF أو صوت)، و[text] النص المستخرج إن كان مستنداً نصياً (Word، Excel، نص…).
 */
class Attachment(val name: String, val mime: String, val bytes: ByteArray, val text: String?) {
    enum class Kind { IMAGE, PDF, TEXT, AUDIO, VIDEO, OTHER }

    val kind: Kind
        get() = when {
            mime.startsWith("image/") -> Kind.IMAGE
            mime == "application/pdf" -> Kind.PDF
            text != null -> Kind.TEXT
            mime.startsWith("audio/") -> Kind.AUDIO
            mime.startsWith("video/") -> Kind.VIDEO
            else -> Kind.OTHER
        }

    val label: String
        get() = when (kind) {
            Kind.IMAGE -> "صورة"; Kind.PDF -> "PDF"; Kind.TEXT -> "مستند"; Kind.AUDIO -> "صوت"; Kind.VIDEO -> "فيديو"; Kind.OTHER -> "ملف"
        }

    companion object {
        /** الحد الأقصى لحجم الملف المرفق. */
        const val MAX_BYTES = 15 * 1024 * 1024

        /** يقرأ الملف من الهاتف ويجهّزه: تُصغَّر الصور، ويُستخرج نص المستندات. */
        fun load(ctx: Context, uri: Uri): Attachment {
            val cr = ctx.contentResolver
            var name = "ملف"
            cr.query(uri, null, null, null, null)?.use { c ->
                val i = c.getColumnIndex(OpenableColumns.DISPLAY_NAME)
                if (i >= 0 && c.moveToFirst()) name = c.getString(i) ?: name
            }
            val bytes = cr.openInputStream(uri)!!.use { it.readBytes() }
            if (bytes.size > MAX_BYTES) error("الملف «$name» أكبر من ١٥ ميجا.")
            val ext = name.substringAfterLast('.', "").lowercase()
            val mime = (cr.getType(uri) ?: "").ifEmpty { guessMime(ext) }.let { if (it == "application/octet-stream") guessMime(ext) else it }

            return when {
                mime.startsWith("image/") -> shrinkImage(name, bytes)
                ext == "docx" -> Attachment(name, mime, bytes, docxText(bytes))
                ext == "xlsx" -> Attachment(name, mime, bytes, xlsxText(bytes))
                ext == "pptx" -> Attachment(name, mime, bytes, pptxText(bytes))
                mime.startsWith("text/") || ext in TEXT_EXT -> Attachment(name, "text/plain", bytes, String(bytes, Charsets.UTF_8))
                else -> Attachment(name, mime, bytes, null)
            }
        }

        private val TEXT_EXT = setOf("txt", "md", "csv", "json", "xml", "html", "htm", "log", "kt", "java", "py", "js", "ts")

        private fun guessMime(ext: String) = when (ext) {
            "jpg", "jpeg" -> "image/jpeg"; "png" -> "image/png"; "webp" -> "image/webp"; "gif" -> "image/gif"
            "pdf" -> "application/pdf"
            "docx" -> "application/vnd.openxmlformats-officedocument.wordprocessingml.document"
            "xlsx" -> "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
            "pptx" -> "application/vnd.openxmlformats-officedocument.presentationml.presentation"
            "mp3" -> "audio/mpeg"; "wav" -> "audio/wav"; "m4a" -> "audio/mp4"; "ogg" -> "audio/ogg"
            "mp4" -> "video/mp4"
            in TEXT_EXT -> "text/plain"
            else -> "application/octet-stream"
        }

        /** تصغير الصورة (أطول ضلع ١٦٠٠) وضغطها JPEG، لتناسب حدود الذكاء على الإنترنت. */
        private fun shrinkImage(name: String, bytes: ByteArray): Attachment {
            val bmp = BitmapFactory.decodeByteArray(bytes, 0, bytes.size) ?: error("تعذّر قراءة الصورة «$name».")
            val scale = minOf(1f, 1600f / maxOf(bmp.width, bmp.height))
            val out = if (scale < 1f) Bitmap.createScaledBitmap(bmp, (bmp.width * scale).toInt(), (bmp.height * scale).toInt(), true) else bmp
            val buf = ByteArrayOutputStream()
            out.compress(Bitmap.CompressFormat.JPEG, 85, buf)
            return Attachment(name, "image/jpeg", buf.toByteArray(), null)
        }

        /** نصوص ملف Office (zip): يجمع محتوى ملفات XML المطلوبة ويحذف الوسوم. */
        private fun zipXmlText(bytes: ByteArray, pick: (String) -> Boolean, paragraph: Regex): String {
            val parts = sortedMapOf<String, String>()
            ZipInputStream(bytes.inputStream()).use { z ->
                while (true) {
                    val e = z.nextEntry ?: break
                    if (!e.isDirectory && pick(e.name)) parts[e.name] = String(z.readBytes(), Charsets.UTF_8)
                }
            }
            return parts.values.joinToString("\n") { xml ->
                xml.replace(paragraph, "\n")
                    .replace(Regex("<[^>]+>"), "")
                    .replace("&amp;", "&").replace("&lt;", "<").replace("&gt;", ">").replace("&quot;", "\"").replace("&apos;", "'")
                    .replace(Regex("\n{3,}"), "\n\n")
            }.trim()
        }

        private fun docxText(b: ByteArray) =
            zipXmlText(b, { it == "word/document.xml" }, Regex("</w:p>|<w:br/>|<w:tab/>"))

        private fun xlsxText(b: ByteArray) =
            zipXmlText(b, { it == "xl/sharedStrings.xml" || it.startsWith("xl/worksheets/sheet") }, Regex("</si>|</row>|</c>"))

        private fun pptxText(b: ByteArray) =
            zipXmlText(b, { it.startsWith("ppt/slides/slide") && it.endsWith(".xml") }, Regex("</a:p>"))
    }
}
