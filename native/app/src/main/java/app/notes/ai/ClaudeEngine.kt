package app.notes.ai

import android.util.Base64
import app.notes.data.Msg
import app.notes.data.Note
import app.notes.data.Section
import app.notes.data.path
import com.anthropic.client.AnthropicClient
import com.anthropic.client.okhttp.AnthropicOkHttpClient
import com.anthropic.errors.AnthropicIoException
import com.anthropic.errors.AnthropicServiceException
import com.anthropic.errors.InternalServerException
import com.anthropic.errors.NotFoundException
import com.anthropic.errors.PermissionDeniedException
import com.anthropic.errors.RateLimitException
import com.anthropic.errors.UnauthorizedException
import com.anthropic.models.beta.messages.BetaBase64ImageSource
import com.anthropic.models.beta.messages.BetaBase64PdfSource
import com.anthropic.models.beta.messages.BetaContentBlockParam
import com.anthropic.models.beta.messages.BetaImageBlockParam
import com.anthropic.models.beta.messages.BetaPlainTextSource
import com.anthropic.models.beta.messages.BetaRequestDocumentBlock
import com.anthropic.models.beta.messages.BetaStopReason
import com.anthropic.models.beta.messages.BetaTextBlockParam
import com.anthropic.models.beta.messages.BetaCacheControlEphemeral
import com.anthropic.models.beta.messages.MessageCreateParams
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/**
 * Claude من Anthropic على الإنترنت، عبر مكتبة Anthropic الرسمية.
 * يقرأ الصور وPDF والمستندات، وله صلاحيات التطبيق نفسها (أوامر، تصنيف، تلخيص، ربط).
 * المفتاح يُحفظ على الهاتف ويُرسل إلى Anthropic وحدها.
 */
class ClaudeEngine(key: String, private val model: String) : AiEngine {
    override val name = "Claude 🌐"

    private val client: AnthropicClient = AnthropicOkHttpClient.builder().apiKey(key).build()

    override suspend fun complete(system: String, user: String): String? =
        generate(system, listOf("user" to user), maxTokens = 4000).ifBlank { null }

    override suspend fun extractMemories(system: String, user: String): String? =
        generate(system, listOf("user" to user), maxTokens = 4000).ifBlank { null }

    override suspend fun summarizeChat(title: String, transcript: String): String? =
        generate(CHAT_SUMMARY_SYSTEM, listOf("user" to "عنوان المحادثة: $title\n\n${transcript.takeLast(60_000)}"), maxTokens = 4000)
            .ifBlank { null }

    override suspend fun extract(a: Attachment): String? =
        generate(EXTRACT_SYSTEM, listOf("user" to "استخرج محتوى الملف «${a.name}»."), maxTokens = 16000, attachments = listOf(a))
            .ifBlank { null }

    override fun canRead(a: Attachment) =
        a.kind == Attachment.Kind.IMAGE || a.kind == Attachment.Kind.PDF || a.kind == Attachment.Kind.TEXT

    override suspend fun reply(
        history: List<Msg>, memory: List<Note>, input: String, section: Section?, overview: String, attachments: List<Attachment>,
    ): String {
        val turns = history.dropLast(1).takeLast(12).map { it.role to it.text } + ("user" to input)
        val (stable, volatile) = Persona.parts(memory, section, overview)
        return generate(volatile, turns, maxTokens = 8000, attachments = attachments, cachedPrefix = stable)
    }

    override suspend fun classify(text: String, sections: List<Section>): Section? {
        val list = sections.mapIndexed { i, s -> "${i + 1}. ${s.path(sections)}" }.joinToString("\n")
        val out = generate(
            "أنت مصنِّف ملاحظات. اختر القسم الأنسب للملاحظة من القائمة، وأجب برقم القسم فقط دون أي كلمة أخرى.\n$list",
            listOf("user" to "الملاحظة: ${text.take(1000)}"), maxTokens = 2000,
        )
        val n = Regex("\\d+").find(out.map { c -> if (c in '٠'..'٩') '0' + (c - '٠') else c }.joinToString(""))
            ?.value?.toIntOrNull() ?: return null
        return sections.getOrNull(n - 1)
    }

    override suspend fun summarize(section: Section, notes: List<Note>): String? {
        val sb = StringBuilder()
        for (n in notes.asReversed()) {
            val line = "- ${n.text.take(500)}\n"
            if (sb.length + line.length > 30_000) break
            sb.append(line)
        }
        return generate(
            "أنت تلخّص كتاب «${section.name}» من ملاحظات المستخدم الشخصية. اكتب بالعربية ملخصاً قصيراً (٣ إلى ٥ نقاط تبدأ بـ \"- \") يبرز أهم ما فيه وما يتكرر، ثم سطراً واحداً بخطوة مقترحة. لا تخترع شيئاً ليس في الملاحظات.",
            listOf("user" to "الملاحظات:\n$sb"), maxTokens = 4000,
        ).ifBlank { null }
    }

    override suspend fun plan(text: String, sections: List<Section>, extra: String): List<AppAction> =
        ActionPlanner.parse(generate(ActionPlanner.prompt(sections, extra), listOf("user" to text.take(1000)), maxTokens = 4000))

    override suspend fun relate(note: Note, candidates: List<Note>): List<Relation> =
        RelatePrompt.parse(
            generate(RelatePrompt.SYSTEM, listOf("user" to RelatePrompt.user(note, candidates)), maxTokens = 3000),
            note, candidates,
        )

    /** طلب واحد إلى Claude. الرسائل تتناوب (مستخدم/Claude) وتبدأ بالمستخدم، والمرفقات مع آخر رسالة. */
    private suspend fun generate(
        system: String, turns: List<Pair<String, String>>, maxTokens: Long, attachments: List<Attachment> = emptyList(),
        cachedPrefix: String? = null,
    ): String = withContext(Dispatchers.IO) {
        // دمج الرسائل المتتالية من الطرف نفسه، وإسقاط ما يسبق أول رسالة للمستخدم
        val merged = mutableListOf<Pair<String, String>>()
        for ((role, text) in turns) {
            val r = if (role == "user") "user" else "assistant"
            if (merged.isEmpty() && r != "user") continue
            if (merged.isNotEmpty() && merged.last().first == r) merged[merged.lastIndex] = r to merged.last().second + "\n\n" + text
            else merged += r to text
        }

        val b = MessageCreateParams.builder()
            .model(model)
            .maxTokens(maxTokens)
        if (cachedPrefix == null) b.system(system)
        else {
            // العقل كاملاً في أول التعليمات ومخزَّن مؤقتاً، فلا يُحتسب بالسعر الكامل في كل رسالة
            b.systemOfBetaTextBlockParams(
                listOfNotNull(
                    BetaTextBlockParam.builder().text(cachedPrefix)
                        .cacheControl(BetaCacheControlEphemeral.builder().build()).build(),
                    system.takeIf { it.isNotBlank() }?.let { BetaTextBlockParam.builder().text(it).build() },
                ),
            )
        }
        // إن رفض النموذج طلباً بسبب ضوابط السلامة، يعيده الخادم تلقائياً على نموذج بديل مناسب
        if (!model.contains("haiku")) b.addBeta("server-side-fallback-2026-07-01").fallbacksDefault()

        merged.forEachIndexed { i, (role, text) ->
            val last = i == merged.lastIndex
            when {
                role == "assistant" -> b.addAssistantMessage(text)
                last && attachments.isNotEmpty() -> b.addUserMessageOfContentBlockParams(
                    attachments.mapNotNull { block(it) } + BetaContentBlockParam.ofText(text.ifBlank { "اقرأ المرفق." }),
                )
                else -> b.addUserMessage(text)
            }
        }

        val msg = try {
            client.beta().messages().create(b.build())
        } catch (e: UnauthorizedException) {
            throw ClaudeException("مفتاح Claude غير صحيح. راجعه في صفحة النماذج.")
        } catch (e: PermissionDeniedException) {
            throw ClaudeException("مفتاح Claude لا يملك صلاحية هذا النموذج.")
        } catch (e: NotFoundException) {
            throw ClaudeException("النموذج $model غير متاح لحسابك. اختر نموذجاً آخر في صفحة النماذج.")
        } catch (e: RateLimitException) {
            throw ClaudeException("وصلت حد الاستخدام المسموح مؤقتاً. جرّب بعد قليل.")
        } catch (e: InternalServerException) {
            throw ClaudeException("خوادم Claude مشغولة الآن. جرّب بعد قليل.")
        } catch (e: AnthropicServiceException) {
            val type = e.errorType().map { it.toString() }.orElse("")
            throw ClaudeException(
                if (type.contains("billing", ignoreCase = true)) "رصيد حسابك في Anthropic لا يكفي. أضف رصيداً من console.anthropic.com."
                else "خطأ من Claude: ${e.message?.take(160) ?: type}",
            )
        } catch (e: AnthropicIoException) {
            throw ClaudeException("تعذّر الاتصال بـ Claude. تأكد من الإنترنت.")
        }

        if (msg.stopReason().orElse(null) == BetaStopReason.REFUSAL) throw ClaudeException("اعتذر Claude عن هذا الطلب.")
        msg.content().mapNotNull { it.text().orElse(null)?.text() }.joinToString("").trim()
    }

    /** تحويل المرفق إلى كتلة يفهمها Claude: صورة، أو PDF، أو مستند نصي. */
    private fun block(a: Attachment): BetaContentBlockParam? = when (a.kind) {
        Attachment.Kind.IMAGE -> BetaContentBlockParam.ofImage(
            BetaImageBlockParam.builder().source(
                BetaBase64ImageSource.builder()
                    .data(Base64.encodeToString(a.bytes, Base64.NO_WRAP))
                    .mediaType(BetaBase64ImageSource.MediaType.of(a.mime))
                    .build(),
            ).build(),
        )
        Attachment.Kind.PDF -> BetaContentBlockParam.ofDocument(
            BetaRequestDocumentBlock.builder()
                .source(BetaBase64PdfSource.builder().data(Base64.encodeToString(a.bytes, Base64.NO_WRAP)).build())
                .title(a.name)
                .build(),
        )
        Attachment.Kind.TEXT -> BetaContentBlockParam.ofDocument(
            BetaRequestDocumentBlock.builder()
                .source(BetaPlainTextSource.builder().data(a.text.orEmpty()).build())
                .title(a.name)
                .build(),
        )
        else -> null
    }

    companion object {
        /** نماذج Claude المتاحة للاختيار (الأحدث من كل فئة). */
        val MODELS = listOf(
            "claude-opus-5-5" to "Opus 5.5 — الأذكى",
            "claude-sonnet-5-5" to "Sonnet 5.5 — متوازن وأرخص",
            "claude-haiku-5-5" to "Haiku 5.5 — الأسرع والأرخص",
        )
        const val DEFAULT_MODEL = "claude-opus-5-5"
    }
}

class ClaudeException(message: String) : Exception(message)
