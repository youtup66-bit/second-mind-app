package app.notes.ai

import android.content.Context
import app.notes.data.Msg
import app.notes.data.Note
import app.notes.data.Section
import app.notes.data.path
import com.google.mediapipe.tasks.genai.llminference.LlmInference
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import java.io.File

/** نموذج لغوي يعمل على الهاتف نفسه؛ لا يغادر كلامك الجهاز. */
class LocalEngine(
    private val ctx: Context,
    private val file: File,
    override val name: String,
    private val template: Template,
) : AiEngine {
    private var llm: LlmInference? = null

    /** تحميل النموذج في الذاكرة (أول رد فقط يأخذ وقتاً). */
    private fun model(): LlmInference = llm ?: LlmInference.createFromOptions(
        ctx,
        LlmInference.LlmInferenceOptions.builder()
            .setModelPath(file.absolutePath)
            .setMaxTokens(MAX_TOKENS)
            .build(),
    ).also { llm = it }

    /** النموذج على الهاتف لا يحتمل طلبين في وقت واحد (رد وربط في الخلفية). */
    private val lock = Mutex()

    override suspend fun relate(note: Note, candidates: List<Note>): List<Relation> =
        RelatePrompt.parse(generate(RelatePrompt.SYSTEM, RelatePrompt.user(note, candidates)), note, candidates)

    /** النموذج الصغير على الهاتف يقرأ نصوص المستندات فقط (لا صور ولا PDF). */
    override fun canRead(a: Attachment) = a.kind == Attachment.Kind.TEXT

    override suspend fun reply(
        history: List<Msg>, memory: List<Note>, input: String, section: Section?, overview: String, attachments: List<Attachment>,
    ): String =
        lock.withLock {
            withContext(Dispatchers.Default) {
                // ذاكرته صغيرة: جزء من نص المستند فقط
                val docs = attachments.filter { it.text != null }
                    .joinToString("\n") { "محتوى «${it.name}»: ${it.text!!.take(900)}" }
                val full = if (docs.isEmpty()) input else "$docs\n\n$input"
                val raw = model().generateResponse(buildPrompt(history, memory, full, section, overview))
                clean(raw).ifBlank { "…" }
            }
        }

    fun close() { llm?.close(); llm = null }

    private fun systemText(memory: List<Note>, section: Section?, overview: String): String = buildString {
        append("أنت «عقلي»، مساعد ملاحظات شخصي على هاتف المستخدم، وترى ملاحظاته المحفوظة في التطبيق. ")
        append("ترد بالعربية بإيجاز ولطف، وتساعده على ترتيب أفكاره، وتقترح خطوة عملية عند الحاجة. ")
        if (section != null) append("حُفظ كلامه الأخير في قسم «${section.name}».")
        if (overview.isNotBlank()) append("\nمحتويات عقله (أجب منها بدقة، ولا تخترع ما ليس فيها):\n").append(overview)
        if (memory.isNotEmpty()) {
            append("\nملاحظات سابقة له قد تفيدك (استعن بها إن كانت ذات صلة):")
            memory.forEach { append("\n- ").append(it.text.take(160)) }
        }
    }

    override suspend fun classify(text: String, sections: List<Section>): Section? {
        val list = sections.mapIndexed { i, s -> "${i + 1}. ${s.path(sections)}" }.joinToString("\n")
        val out = generate(
            "أنت مصنِّف ملاحظات. اقرأ الملاحظة واختر القسم الأنسب لها من القائمة. أجب برقم القسم فقط دون أي كلمة أخرى.\n$list",
            "الملاحظة: ${text.take(400)}\nرقم القسم:",
        )
        val n = Regex("\\d+").find(toLatinDigits(out))?.value?.toIntOrNull() ?: return null
        return sections.getOrNull(n - 1)
    }

    override suspend fun summarizeChat(title: String, transcript: String): String? =
        generate(CHAT_SUMMARY_SYSTEM, "عنوان المحادثة: $title\n${transcript.takeLast(1200)}").ifBlank { null }

    override suspend fun plan(text: String, sections: List<Section>, extra: String): List<AppAction> =
        ActionPlanner.parse(generate(ActionPlanner.prompt(sections, extra.take(400)), text.take(400)))

    override suspend fun summarize(section: Section, notes: List<Note>): String? {
        // الأحدث أولاً حتى يتسع النص لحجم النموذج
        val sb = StringBuilder()
        for (n in notes.asReversed()) {
            val line = "- ${n.text.take(200)}\n"
            if (sb.length + line.length > 1400) break
            sb.append(line)
        }
        return generate(
            "أنت تلخّص كتاب «${section.name}» من ملاحظات المستخدم الشخصية. اكتب بالعربية ملخصاً قصيراً (٣ إلى ٥ نقاط) يبرز أهم ما فيه وما يتكرر، ثم سطراً واحداً بخطوة مقترحة.",
            "الملاحظات:\n$sb",
        ).ifBlank { null }
    }

    /** طلب واحد بلا سجل محادثة. */
    private suspend fun generate(system: String, user: String): String = lock.withLock {
        withContext(Dispatchers.Default) { clean(model().generateResponse(format(system, listOf("user" to user)))) }
    }

    private fun toLatinDigits(s: String) = s.map { c -> if (c in '٠'..'٩') '0' + (c - '٠') else c }.joinToString("")

    private fun buildPrompt(history: List<Msg>, memory: List<Note>, input: String, section: Section?, overview: String): String {
        // آخر الرسائل قبل الحالية، باختصار لتبقى ضمن حجم النموذج الصغير
        val past = history.dropLast(1).takeLast(if (overview.isBlank()) 6 else 2).map { it.role to it.text.take(200) }
        return format(systemText(memory, section, overview), past + ("user" to input))
    }

    private fun format(sys: String, turns: List<Pair<String, String>>): String {
        return when (template) {
            Template.GEMMA -> buildString {
                turns.forEachIndexed { i, (role, text) ->
                    val r = if (role == "user") "user" else "model"
                    append("<start_of_turn>").append(r).append('\n')
                    if (i == 0) append(sys).append("\n\n")
                    append(text).append("<end_of_turn>\n")
                }
                append("<start_of_turn>model\n")
            }
            Template.CHATML -> buildString {
                append("<|im_start|>system\n").append(sys).append("<|im_end|>\n")
                turns.forEach { (role, text) ->
                    append("<|im_start|>").append(if (role == "user") "user" else "assistant").append('\n')
                    append(text).append("<|im_end|>\n")
                }
                append("<|im_start|>assistant\n")
            }
        }
    }

    private fun clean(s: String) = s
        .replace(Regex("<think>[\\s\\S]*?</think>"), "")
        .replace(Regex("<end_of_turn>|<start_of_turn>|<\\|im_end\\|>|<\\|im_start\\|>|<eos>"), "")
        .trim()

    companion object { const val MAX_TOKENS = 1280 }
}
