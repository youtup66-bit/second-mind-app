package app.notes.ai

import app.notes.data.Msg
import app.notes.data.Note
import app.notes.data.Section

/** توحيد الكتابة العربية للمطابقة: حذف التشكيل، وتوحيد الألف والتاء المربوطة والياء. */
object Arabic {
    private val diacritics = Regex("[\\u064B-\\u0652\\u0640]")
    fun normalize(s: String): String = s.lowercase()
        .replace(diacritics, "")
        .replace(Regex("[أإآ]"), "ا")
        .replace('ة', 'ه')
        .replace('ى', 'ي')
        .replace('ؤ', 'و')
        .replace('ئ', 'ي')

    fun words(s: String): List<String> =
        normalize(s).split(Regex("[^\\p{L}\\p{N}]+")).filter { it.length >= 2 }
}

/** تصنيف مبدئي بالكلمات الدالة. سيحلّ محله النموذج المحلي في المرحلة ٣. */
object Classifier {
    fun classify(text: String, sections: List<Section>): Section {
        val words = Arabic.words(text)
        var best = sections.first()
        var bestScore = 0
        for (s in sections) {
            val kws = Arabic.words(s.keywords + " " + s.name)
            val score = words.count { w -> kws.any { k -> w == k || (k.length >= 3 && w.contains(k)) } }
            if (score > bestScore) { best = s; bestScore = score }
        }
        if (bestScore == 0) sections.firstOrNull { it.name == "تفكير" }?.let { best = it }
        return best
    }
}

/** تعليمات تلخيص محادثة لذاكرة المحادثات. */
const val CHAT_SUMMARY_SYSTEM =
    "لخّص هذه المحادثة بين المستخدم ومساعده ليُرجع إليها لاحقاً في محادثات جديدة. " +
        "اكتب بالعربية نقاطاً قصيرة تبدأ بـ «- » تحت هذه العناوين (اذكر فقط ما له محتوى): " +
        "المواضيع، القرارات، الحلول والاقتراحات، المهام المتفق عليها، أسئلة معلّقة. " +
        "اذكر الأرقام والأسماء والتواريخ كما وردت، ولا تخترع شيئاً."

/** تعليمات استخراج محتوى ملف ليُحفظ في عقل المستخدم. */
const val EXTRACT_SYSTEM =
    "أنت تستخرج محتوى ملف أرفقه المستخدم ليُحفظ في عقله ويُرجع إليه لاحقاً بدل الملف نفسه. " +
        "انسخ كل النصوص والأرقام والعناوين كما هي بلا حذف، والجداول صفاً صفاً بصيغة: عمود | عمود. " +
        "إن كان صورة فصِف ما فيها بدقة: الأشياء وأعدادها وأماكنها، وكل نص ظاهر. إن كان صوتاً فاكتب ما يقال فيه. " +
        "لا تضف تحليلاً ولا رأياً، واكتب بلغة الملف نفسه."

/** تعليمات الذكاء على الإنترنت (Gemini وClaude): الشخصية، وعقل المستخدم الذي يستند إليه. */
object Persona {
    /** فاصل بين الجزء الثابت من العقل (كل الملاحظات) والجزء المتغير (ما يخص الرسالة الحالية). */
    const val SPLIT = "\n<<<SPLIT>>>\n"

    /**
     * يعيد (ثابت، متغير): الثابت = الشخصية + كل ملاحظاته (يتغير قليلاً فيُخزَّن مؤقتاً لدى Gemini وClaude)،
     * والمتغير = ما يخص هذه الرسالة (القسم، وأعداد الأقسام، وأقرب الملاحظات، والمحادثات السابقة).
     */
    fun parts(memory: List<Note>, section: Section?, overview: String): Pair<String, String> {
        val mindAll = if (overview.contains(SPLIT)) overview.substringBefore(SPLIT) else ""
        val mindNow = if (overview.contains(SPLIT)) overview.substringAfter(SPLIT) else overview
        val stable = buildString {
            append("أنت «عقلي»، المساعد الشخصي في تطبيق Note AI. التطبيق عقل ثانٍ للمستخدم: يحفظ ملاحظاته وأفكاره ومهامه، ")
            append("ودورك أن تحاوره مستنداً إلى ما في عقله، كمن يعرفه جيداً ويتذكر كل ما قاله.\n")
            append("- استند إلى عقله في كل رد: اذكر صراحة ما يتصل بكلامه من ملاحظاته (مثل: كتبتَ في ٣ مايو أن…)، واربط بينها.\n")
            append("- إن سأل عن شيء في عقله فأجب منه بدقة، وإن لم تجده فيه فقل ذلك بوضوح ثم أجب من معرفتك العامة إن أمكن.\n")
            append("- لا تخترع ملاحظة أو تاريخاً أو تفصيلاً ليس في عقله.\n")
            append("- إن سأل عن محادثة سابقة أو طلب متابعة خطة أو حل اقترحته، فاستعن بملخصات المحادثات ومقتطفاتها، واذكر متى كانت.\n")
            append("- إن وجدت «تنبيه مراجعة» يتصل بكلامه (سؤال معلّق، مهمة متأخرة، تعارض) فذكّره به بلطف.\n")
            append("- ميّز في ذاكرته بين الحقيقة والقرار والافتراض والاقتراح، وما وُسم «قديم» لا تعامله كحالي بل اذكر ما حلّ محله.\n")
            append("- ردّ بالعربية البسيطة الدافئة بإيجاز (٢ إلى ٥ جمل)، إلا إن طلب تقريراً أو قائمة فاكتبها كاملة منظمة. ")
            append("عند طلب حل قدّم خطوات قصيرة تبدأ كل منها بـ \"- \". إن أرفق ملفاً أو صورة فاقرأه وأجب عنه.\n")
            append("- كن صريحاً بلطف، واختم غالباً بسؤال واحد أو خطوة تالية صغيرة.")
            if (mindAll.isNotBlank()) append("\n\n=== عقل المستخدم: كل ما في التطبيق (ملاحظات، محادثات سابقة، ملفات، ملخصات، إعدادات) ===\n").append(mindAll)
        }
        val volatile = buildString {
            if (section != null) append("حُفظ كلامه الأخير ملاحظةً في قسم «${section.name}».\n")
            if (mindNow.isNotBlank()) append(mindNow).append('\n')
            if (memory.isNotEmpty()) {
                append("ملاحظات قريبة من كلامه الآن:\n")
                memory.forEach { append("- ").append(it.text.take(400).replace(Regex("\\s+"), " ")).append('\n') }
            }
        }.trim()
        return stable to volatile
    }

    fun online(memory: List<Note>, section: Section?, overview: String): String =
        parts(memory, section, overview).let { (a, b) -> if (b.isEmpty()) a else "$a\n\n$b" }
}

/** هل الرسالة سؤال عن ملاحظاته المحفوظة؟ (فيُجاب منها ولا تُحفظ ملاحظةً جديدة) */
object MemoryAsk {
    private val about = Regex("(ملاحظ|كتبت|ذكرت|سجلت|دونت|حفظت|كتبي|كتاب|اقسام|قسم|عقلي|ذاكرت)")
    private val ask = Regex("(^|\\s)(هل|ما|ماذا|اين|كم|متي|اعرض|اذكر|عدد|اخبرني|قل لي|تري|تعرف|وش|شو|ايش|لخص|ابحث|اعطني|هات)(\\s|$)|[؟?]")
    fun isAsk(text: String): Boolean {
        val t = Arabic.normalize(text)
        return about.containsMatchIn(t) && ask.containsMatchIn(t)
    }
}

/** الذاكرة: يبحث في كل الملاحظات السابقة (من كل المحادثات) عن الأقرب لما تقوله الآن. */
object Recall {
    fun find(all: List<Note>, query: String, limit: Int = 3): List<Note> {
        val q = Arabic.words(query).filter { it.length >= 3 }.toSet()
        if (q.isEmpty()) return emptyList()
        return all.map { n -> n to Arabic.words(n.text).count { it in q } }
            .filter { it.second > 0 }
            .sortedWith(compareByDescending<Pair<Note, Int>> { it.second }.thenByDescending { it.first.time })
            .take(limit)
            .map { it.first }
    }
}

/** واجهة موحدة لأي ذكاء صناعي (محلي على الهاتف أو غيره)، ليختار المستخدم بينها. */
interface AiEngine {
    val name: String
    /**
     * [section] القسم الذي حُفظ فيه كلامه (null إن كان سؤالاً عن ملاحظاته فلم يُحفظ)،
     * و[overview] نظرة على محتويات عقله (أقسامه وملاحظاته) ليجيب منها.
     */
    suspend fun reply(
        history: List<Msg>, memory: List<Note>, input: String, section: Section?, overview: String = "",
        attachments: List<Attachment> = emptyList(),
    ): String

    /** ملخص محادثة ليُرجع إليها لاحقاً؛ null إن لم يستطع. */
    suspend fun summarizeChat(title: String, transcript: String): String? = null

    /** يستخرج محتوى ملف (نصوص، أرقام، جداول، وصف صورة) ليُحفظ في العقل؛ null إن لم يستطع. */
    suspend fun extract(a: Attachment): String? = null

    /** هل يقرأ هذا الذكاء هذا النوع من الملفات؟ */
    fun canRead(a: Attachment): Boolean = false

    /** تصنيف بالذكاء الصناعي؛ null يعني استخدم التصنيف بالكلمات. */
    suspend fun classify(text: String, sections: List<Section>): Section? = null

    /** تلخيص كتاب؛ null يعني أن المحرك لا يلخّص. */
    suspend fun summarize(section: Section, notes: List<Note>): String? = null

    /** تحويل طلب بلغة المستخدم إلى أوامر للتطبيق؛ قائمة فارغة إن لم يكن أمراً. */
    /** [extra] سياق إضافي للأوامر (المشاريع والمهام الحالية). */
    suspend fun plan(text: String, sections: List<Section>, extra: String = ""): List<AppAction> = emptyList()

    /** أي الملاحظات المرشحة مرتبطة فعلاً بـ[note]؟ (مع السبب) */
    suspend fun relate(note: Note, candidates: List<Note>): List<Relation> = emptyList()

    /** طلب عام (تعليمات + نص)؛ null إن لم يستطع. */
    suspend fun complete(system: String, user: String): String? = null

    /** يقترح ما يُحفظ في الذاكرة طويلة المدى من حوار (JSON خام)؛ null إن لم يستطع. */
    suspend fun extractMemories(system: String, user: String): String? = null
}

/** محرك أساسي بلا نموذج: يؤكد الحفظ ويذكّر بالملاحظات المرتبطة. يُستبدل بنموذج محلي في المرحلة ٢. */
class BasicEngine : AiEngine {
    override val name = "أساسي (بلا نموذج)"

    override suspend fun reply(
        history: List<Msg>, memory: List<Note>, input: String, section: Section?, overview: String, attachments: List<Attachment>,
    ): String {
        // بلا نموذج: يعرض ما في عقله كما هو عند السؤال عنه
        if (section == null) return if (overview.isNotBlank()) "هذا ما في عقلك:\n\n$overview" else "لا ملاحظات بعد."
        val sb = StringBuilder("حفظتها في كتاب ${section.icon} ${section.name}.")
        if (memory.isNotEmpty()) {
            sb.append("\n\nتذكّرت أنك كتبت سابقاً:")
            memory.forEach { sb.append("\n• ").append(it.text.take(120)) }
        }
        return sb.toString()
    }
}
