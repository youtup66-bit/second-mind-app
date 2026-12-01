package app.notes.ui

import androidx.compose.runtime.getValue
import android.provider.Settings
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import app.notes.ai.AiEngine
import app.notes.ai.BasicEngine
import app.notes.BubblePrefs
import app.notes.FloatingService
import app.notes.ai.ActionPlanner
import app.notes.ai.AppAction
import app.notes.ai.Arabic
import app.notes.ai.Classifier
import app.notes.ai.Relation
import app.notes.ai.MemoryAsk
import app.notes.data.Backup
import app.notes.data.path
import app.notes.ai.Links
import app.notes.ai.SectionLink
import app.notes.ai.SuggestedLink
import app.notes.ai.InstalledModel
import app.notes.ai.LocalEngine
import app.notes.ai.GeminiEngine
import app.notes.ai.ClaudeEngine
import app.notes.ai.Attachment
import app.notes.ai.Persona
import app.notes.brain.BrainRegistry
import app.notes.brain.ChatConnector
import app.notes.brain.ContextBuilder
import app.notes.brain.FilesConnector
import app.notes.brain.EpisodesConnector
import app.notes.brain.Consolidator
import app.notes.brain.Insight
import app.notes.brain.InsightsConnector
import app.notes.brain.MemKind
import app.notes.brain.Memory
import app.notes.brain.MemoryConnector
import app.notes.brain.MemoryLogic
import app.notes.brain.ProjectsConnector
import app.notes.brain.TasksConnector
import app.notes.data.Project
import app.notes.data.Task
import app.notes.brain.KType
import app.notes.brain.NotesConnector
import app.notes.brain.PrefsConnector
import app.notes.brain.Retriever
import app.notes.brain.SummariesConnector
import app.notes.ai.ModelManager
import app.notes.ai.Recall
import app.notes.ai.Embedder
import app.notes.ai.Semantic
import app.notes.data.Conversation
import app.notes.brain.KItem
import app.notes.data.Db
import app.notes.data.Msg
import app.notes.data.Note
import app.notes.data.Repo
import app.notes.data.Section
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File

class AppState(private val repo: Repo, val models: ModelManager, private val scope: CoroutineScope) {
    var sections by mutableStateOf(listOf<Section>())
    /** كل الملاحظات والروابط المقترحة (لشاشة العقل). */
    var allNotes by mutableStateOf(listOf<Note>())
        private set
    var links by mutableStateOf(listOf<SuggestedLink>())
        private set
    var sectionLinks by mutableStateOf(listOf<SectionLink>())
        private set
    /** تنبيهات المراجعة الدورية، وحالة المراجعة. */
    var insights by mutableStateOf(listOf<Insight>())
        private set
    var reviewStatus by mutableStateOf("")
        private set

    /** النسخ السابقة للملاحظات المعدّلة. */
    var noteHistory by mutableStateOf(mapOf<Long, List<Pair<String, Long>>>())
        private set

    /** الذاكرة طويلة المدى (الحالية والقديمة). */
    var memories by mutableStateOf(listOf<Memory>())
        private set

    /** المشاريع ومهامها وما رُبط بها. */
    var projects by mutableStateOf(listOf<Project>())
        private set
    var tasks by mutableStateOf(listOf<Task>())
        private set
    var projectLinks by mutableStateOf(mapOf<Long, List<String>>())
        private set

    /** علاقات أكدها الذكاء بين الملاحظات (مع السبب). */
    var relations by mutableStateOf(listOf<Relation>())
        private set
    /** حالة ربط الملاحظات القديمة. */
    var linkStatus by mutableStateOf("")
        private set
    private var linkJob: Job? = null
    var conversations by mutableStateOf(listOf<Conversation>())
    val messages = mutableStateListOf<Msg>()
    var convId by mutableStateOf(0L)
    var busy by mutableStateOf(false)
    var engine: AiEngine by mutableStateOf<AiEngine>(BasicEngine())
        private set
    var installed by mutableStateOf(listOf<InstalledModel>())
        private set
    var status by mutableStateOf("")

    /** نموذج الفهم بالمعنى (إن نُزِّل)، وحالة فهرسة الملاحظات. */
    private var embedder: Embedder? = null
    var embedReady by mutableStateOf(false)
        private set
    var embedStatus by mutableStateOf("")
        private set

    init {
        refresh()
        refreshModels()
        if (models.activePath == CLAUDE) useClaude()
        else if (models.activePath == GEMINI) useGemini()
        else installed.firstOrNull { it.file.absolutePath == models.activePath }?.let { useModel(it) }
        initEmbedder()
    }

    /** تحميل نموذج الفهم إن كان مثبّتاً، ثم إعطاء كل ملاحظة قديمة بصمة معنى. */
    fun initEmbedder() {
        if (embedder != null || !models.embedReady()) return
        embedStatus = "يحمّل نموذج الفهم…"
        scope.launch {
            try {
                embedder = withContext(Dispatchers.Default) { Embedder(models.embedModel, models.embedTokenizer) }
                embedReady = true
                indexMissing()
            } catch (e: Throwable) {
                embedStatus = "تعذّر تشغيل نموذج الفهم: ${e.message ?: e.javaClass.simpleName}"
            }
        }
    }

    private suspend fun indexMissing() {
        val e = embedder ?: return
        val todo = io { repo.notesWithoutVector() }
        todo.forEachIndexed { i, n ->
            embedStatus = "يفهم ملاحظاتك ${i + 1} من ${todo.size}…"
            val v = withContext(Dispatchers.Default) { e.embed(n.text) }
            io { repo.saveVector(n.id, v) }
        }
        embedStatus = "يعمل ✓ (كل الملاحظات مفهومة)"
        if (todo.isNotEmpty()) refresh()
    }

    fun deleteEmbedder() {
        embedder?.close(); embedder = null; embedReady = false; embedStatus = ""
        models.deleteEmbed()
    }

    fun refreshModels() { installed = models.installed() }

    /** اختيار نموذج محلي، أو null للمحرك الأساسي بلا نموذج. */
    /** الذكاء على الإنترنت (Gemini)؛ يحتاج مفتاحاً. */
    fun useGemini(): Boolean {
        if (models.geminiKey.isBlank()) return false
        (engine as? LocalEngine)?.close()
        engine = GeminiEngine(models.geminiKey, models.geminiModel)
        models.activePath = GEMINI
        extractPending()
        summarizePending()
        Consolidator.schedule(models.ctx)
        return true
    }

    val usingGemini get() = engine is GeminiEngine

    /** Claude على الإنترنت؛ يحتاج مفتاحاً. */
    fun useClaude(): Boolean {
        if (models.claudeKey.isBlank()) return false
        (engine as? LocalEngine)?.close()
        engine = runCatching { ClaudeEngine(models.claudeKey, models.claudeModel) }.getOrElse { return false }
        models.activePath = CLAUDE
        extractPending()
        summarizePending()
        Consolidator.schedule(models.ctx)
        return true
    }

    val usingClaude get() = engine is ClaudeEngine

    /** ذكاء على الإنترنت (سياق كبير، ويقرأ الملفات). */
    private val online get() = engine is GeminiEngine || engine is ClaudeEngine

    fun useModel(m: InstalledModel?) {
        (engine as? LocalEngine)?.close()
        engine = if (m == null) BasicEngine() else LocalEngine(models.ctx, m.file, m.label, m.template)
        models.activePath = m?.file?.absolutePath ?: ""
    }

    fun deleteModel(f: File) {
        if (f.absolutePath == models.activePath) useModel(null)
        models.delete(f)
        refreshModels()
    }

    private fun refresh() = scope.launch {
        val (s, c) = io { repo.sections() to repo.conversations() }
        sections = s; conversations = c
        val notes = io { repo.notes() }
        // الخطوط: علاقات أكدها الذكاء فقط (لا تشابه كلمات عشوائي)
        val rel = io { repo.relations() }
        val l = rel.map { SuggestedLink(it.a, it.b, listOf(it.why)) }
        val sl = withContext(Dispatchers.Default) { Links.bySection(l, notes) }
        allNotes = notes; links = l; sectionLinks = sl; relations = rel
        val (pr, tk, pl) = io { Triple(repo.projects(), repo.tasks(), repo.projectLinks()) }
        projects = pr; tasks = tk; projectLinks = pl
        memories = io { repo.memories() }
        insights = io { repo.insights() }
        noteHistory = io { repo.noteHistory() }
    }

    fun newChat() {
        summarizeLater(convId, minNew = 2)
        convId = 0L; messages.clear()
        uiPrefs.edit().remove("last_conv").apply()
    }

    fun openChat(id: Long) = scope.launch {
        if (convId != id) summarizeLater(convId, minNew = 2)
        val list = io { repo.messages(id) }
        convId = id; messages.clear(); messages.addAll(list)
        uiPrefs.edit().putLong("last_conv", id).apply()
    }

    /** عند فتح التطبيق: العودة إلى آخر محادثة لتكملها. */
    fun restoreLastChat() {
        val id = uiPrefs.getLong("last_conv", 0L)
        if (id > 0L && convId == 0L) openChat(id)
    }

    // ================= المشاريع والمهام =================

    fun addProject(name: String, description: String) = scope.launch {
        if (name.isNotBlank()) io { repo.addProject(name.trim(), description.trim()) }
        refresh()
    }

    fun setProjectStatus(id: Long, status: String) = scope.launch { io { repo.updateProject(id, status = status) }; refresh() }

    fun addTask(title: String, projectId: Long, due: Long = 0L) = scope.launch {
        if (title.isNotBlank()) io { repo.addTask(title.trim(), projectId, due) }
        refresh()
    }

    /** إنجاز المهمة أو إعادتها (بضغطة). */
    fun toggleTask(t: Task) = scope.launch {
        io { repo.setTaskStatus(t.id, if (t.status == "done") "todo" else "done") }
        refresh()
    }

    fun deleteTask(id: Long) = scope.launch { io { repo.deleteTask(id) }; refresh() }

    fun unlinkFromProject(projectId: Long, key: String) = scope.launch { io { repo.unlinkFromProject(projectId, key) }; refresh() }

    /** وصف عنصر مربوط بمشروع (للعرض): ملاحظة، أو محادثة، أو ملف. */
    fun describeLink(key: String): String {
        val id = key.substringAfter(':').toLongOrNull() ?: return key
        return when {
            key.startsWith("note:") -> allNotes.firstOrNull { it.id == id }?.let { "📝 ${it.text.take(60)}" } ?: "📝 ملاحظة محذوفة"
            key.startsWith("conv:") -> conversations.firstOrNull { it.id == id }?.let { "💬 ${it.title}" } ?: "💬 محادثة"
            key.startsWith("file:") -> "📎 ملف"
            else -> key
        }
    }

    /** المشاريع والمهام المفتوحة كما يراها منفّذ الأوامر. */
    private fun planContext(): String = buildString {
        if (projects.isNotEmpty()) {
            append("المشاريع الحالية:\n")
            projects.forEach { append("- ${it.name} (${it.status})\n") }
        }
        val open = tasks.filter { it.status != "done" }
        if (open.isNotEmpty()) {
            append("المهام المفتوحة:\n")
            open.take(40).forEach { t -> append("- ${t.title}${projects.firstOrNull { it.id == t.projectId }?.let { " [${it.name}]" } ?: ""}\n") }
        }
    }

    private fun findProject(name: String): Project? {
        val q = Arabic.normalize(name.trim()).removePrefix("مشروع ").trim()
        if (q.isEmpty()) return null
        fun n(p: Project) = Arabic.normalize(p.name)
        return projects.firstOrNull { n(it) == q } ?: projects.firstOrNull { n(it).contains(q) || q.contains(n(it)) }
    }

    private fun findTask(words: String): Task? {
        val q = Arabic.normalize(words.trim()).removePrefix("مهمه ").trim()
        if (q.isEmpty()) return null
        val cands = tasks.filter { Arabic.normalize(it.title).let { t -> t.contains(q) || q.contains(t) || (q.removePrefix("ال").length >= 2 && t.contains(q.removePrefix("ال"))) } }
        return cands.firstOrNull { it.status != "done" } ?: cands.firstOrNull()
    }

    private fun parseDue(s: String): Long =
        runCatching { java.text.SimpleDateFormat("yyyy-MM-dd", java.util.Locale.US).parse(s.trim())?.time ?: 0L }.getOrDefault(0L)

    private fun statusAr(s: String) = when (s) { "done" -> "منجزة"; "doing" -> "جارية"; "archived" -> "مؤرشف"; "active" -> "نشط"; else -> "لم تبدأ" }

    // ================= الذاكرة طويلة المدى =================

    /**
     * بعد كل رد (Gemini أو Claude): يستخرج الذكاء في الخلفية ما يستحق التذكر طويلاً من الحوار،
     * ويُطبَّق دون تكرار، والمعلومة التي تغيّرت يُعلَّم قديمها «قديماً» ولا يُمحى.
     */
    private fun learnLater(cid: Long, userText: String, reply: String) {
        if (!online || userText.isBlank()) return
        scope.launch {
            runCatching {
                val mems = io { repo.memories() }
                val dialog = "هو: $userText\nأنت: ${reply.take(3000)}"
                val current = mems.filter { it.current }
                val known = if (current.size <= 40) current else {
                    val keys = Retriever(MemoryLogic.items(current)).search(dialog, System.currentTimeMillis(), limit = 20).map { it.item.key }
                    current.filter { "mem:${it.id}" in keys }
                }
                val raw = engine.extractMemories(MemoryLogic.SYSTEM, MemoryLogic.user(dialog, known)) ?: return@runCatching
                val plan = MemoryLogic.plan(mems, MemoryLogic.parse(raw))
                if (plan.add.isEmpty()) return@runCatching
                io {
                    val ids = plan.add.map { c -> repo.addMemory(c.kind.id, c.subject, c.text, "conv:$cid") }
                    plan.outdate.forEach { (oldId, idx) -> repo.outdateMemory(oldId, ids[idx]) }
                }
                refresh()
            }
        }
    }

    fun deleteMemory(id: Long) = scope.launch { io { repo.deleteMemory(id) }; refresh() }

    // ================= المراجعة الدورية =================

    private var reviewJob: Job? = null

    /** مراجعة العقل الآن (تعمل تلقائياً كل ١٢ ساعة أيضاً). */
    fun reviewNow() {
        if (reviewJob?.isActive == true) return
        if (!online) { reviewStatus = "المراجعة تحتاج Gemini أو Claude."; return }
        val e = engine
        reviewJob = scope.launch {
            reviewStatus = "يراجع عقلك… (قد يأخذ دقيقة)"
            reviewStatus = try {
                val r = withContext(Dispatchers.IO) { Consolidator(repo, e).run() }
                "تمت ✓ لُخّصت ${r.chatsSummarized} محادثة، وأُضيفت ${r.memoriesAdded} ذكرى، وحُدّث ${r.booksUpdated} كتاب، و${r.insightsAdded} تنبيه جديد."
            } catch (t: Throwable) { "تعذّرت المراجعة: ${t.message ?: "خطأ"}" }
            refresh()
        }
    }

    fun lastReview(): Long = runCatching { repo.meta("last_consolidation")?.toLongOrNull() }.getOrNull() ?: 0L

    fun dismissInsight(id: Long) = scope.launch { io { repo.dismissInsight(id) }; refresh() }

    // ================= ذاكرة المحادثات =================

    private val summarizing = HashSet<Long>()

    /** يلخّص المحادثة إن زادت رسائلها منذ آخر تلخيص [minNew] رسالة فأكثر. */
    private suspend fun summarizeNow(cid: Long, minNew: Int) {
        if (cid == 0L || engine is BasicEngine || !summarizing.add(cid)) return
        try {
            val conv = io { repo.conversations().firstOrNull { it.id == cid } } ?: return
            val msgs = io { repo.messages(cid) }
            if (msgs.size < 2 || msgs.size - conv.summaryCount < minNew) return
            val transcript = msgs.joinToString("\n") { (if (it.role == "user") "هو: " else "أنت: ") + it.text.take(3000) }
            val s = runCatching { engine.summarizeChat(conv.title, transcript) }.getOrNull() ?: return
            io { repo.setConvSummary(cid, s, msgs.size) }
            refresh()
        } finally {
            summarizing.remove(cid)
        }
    }

    private fun summarizeLater(cid: Long, minNew: Int) {
        if (cid == 0L || engine is BasicEngine) return
        scope.launch { summarizeNow(cid, minNew) }
    }

    private var summaryJob: Job? = null

    /** يلخّص في الخلفية المحادثات السابقة التي لا ملخص لها (حتى ٣٠ محادثة). */
    fun summarizePending() {
        if (summaryJob?.isActive == true || engine is BasicEngine) return
        summaryJob = scope.launch {
            val todo = io { repo.conversations() }.filter { it.id != convId && it.summary.isBlank() }.take(30)
            for (c in todo) summarizeNow(c.id, minNew = 2)
        }
    }

    fun send(raw: String, files: List<Attachment> = emptyList()) {
        val text = raw.trim()
        if ((text.isEmpty() && files.isEmpty()) || busy) return
        busy = true
        scope.launch {
            try {
                val shown = if (files.isEmpty()) text else (text + "\n📎 " + files.joinToString("، ") { it.name }).trim()
                if (convId == 0L) {
                    convId = io { repo.newConversation(shown.take(40)) }
                    uiPrefs.edit().putLong("last_conv", convId).apply()
                }
                val id = convId
                val userMsg = io { repo.addMessage(id, "user", shown) }
                messages += userMsg
                // رسالة بمرفقات: تُحفظ الملفات، ويقرأها الذكاء مباشرة (بلا أوامر ولا بحث)
                if (files.isNotEmpty()) { answerFiles(id, text, shown, files, userMsg.id); return@launch }
                // أمر للتطبيق؟ يُعرض للموافقة ولا يُحفظ ملاحظة
                if (engine !is BasicEngine && ActionPlanner.looksLikeCommand(text)) {
                    status = "يفهم طلبك…"
                    val acts = runCatching { engine.plan(text, sections, planContext()) }.getOrDefault(emptyList())
                    if (acts.isNotEmpty()) { proposeActions(id, acts); return@launch }
                }
                // سؤال عن ملاحظاته؟ يُجاب من محتويات عقله ولا يُحفظ ملاحظةً جديدة
                val ask = MemoryAsk.isAsk(text)
                if (ask || !saveMode) {
                    if (!ask && engine is BasicEngine) {
                        messages += io { repo.addMessage(id, "assistant", "لم أحفظها لأن «حفظ» متوقف. اضغط «＋ حفظ» تحت رسالتك إن أردت حفظها.") }
                        return@launch
                    }
                    status = if (ask) "يقرأ ملاحظاتك…" else "يفكر…"
                    val e0 = embedder
                    val qv0 = if (e0 != null) runCatching { withContext(Dispatchers.Default) { e0.embed(text) } }.getOrNull() else null
                    val memory0 = io {
                        val all = repo.notes()
                        if (qv0 != null) Semantic.recall(repo.vectors(), all, qv0, limit = 6).ifEmpty { Recall.find(all, text, 6) }
                        else Recall.find(all, text, 6)
                    }
                    answer(id, text, null, memory0, if (online) mind(text, id) else overview(text, searchK()))
                    return@launch
                }
                // أي ذكاء صناعي (على الهاتف أو الإنترنت) يصنّف ويرد؛ الأساسي بالكلمات فقط
                val local = engine !is BasicEngine
                val where = if (online) "عبر الإنترنت" else "على هاتفك"
                if (local) status = "يصنّف ملاحظتك $where…"
                val section = (if (local) runCatching { engine.classify(text, sections) }.getOrNull() else null)
                    ?: Classifier.classify(text, sections)
                // الذاكرة تُبحث قبل حفظ الملاحظة الجديدة حتى لا تتذكر نفسها
                val e = embedder
                val qv = if (e != null) runCatching { withContext(Dispatchers.Default) { e.embed(text) } }.getOrNull() else null
                val memory = io {
                    val all = repo.notes()
                    // بالمعنى إن توفر نموذج الفهم، وإلا بالكلمات المشتركة
                    if (qv != null) Semantic.recall(repo.vectors(), all, qv).ifEmpty { Recall.find(all, text) }
                    else Recall.find(all, text)
                }
                // عند السؤال يبحث في ملاحظاته؛ الرسائل العادية تكفيها أقرب الملاحظات (memory)
                val question = text.contains('؟') || text.contains('?')
                // الذكاء على الإنترنت يرى «صورة من عقله» مع كل رسالة؛ الصغير على الهاتف عند السؤال فقط
                val ov = when {
                    online -> mind(text, id)
                    local && question -> overview(text, searchK())
                    else -> ""
                }
                val noteId = io { repo.addNote(text, section.id, id) }
                if (qv != null) io { repo.saveVector(noteId, qv) }
                answer(id, text, section, memory, ov)
                relateLater(Note(noteId, text, section.id, id, System.currentTimeMillis()))
            } finally {
                busy = false
                status = ""
                refresh()
            }
        }
    }

    /** رد الذكاء وحفظه في المحادثة. */
    /** رد على رسالة فيها ملفات: ما يقرؤه الذكاء الحالي يُرسل إليه، وما لا يقرؤه يُذكر بوضوح. */
    private suspend fun answerFiles(convId: Long, text: String, shown: String, files: List<Attachment>, msgId: Long) {
        // حفظ الملفات على الهاتف مع محتواها النصي إن وُجد (والصور وPDF يُستخرج محتواها بعد الرد)
        io {
            val dir = java.io.File(models.ctx.filesDir, "attachments").apply { mkdirs() }
            files.forEach { a ->
                val f = java.io.File(dir, "${System.currentTimeMillis()}_${a.name.replace(Regex("[/\\\\:]"), "_")}")
                f.writeBytes(a.bytes)
                repo.addFile(msgId, convId, a.name, a.mime, f.absolutePath, a.text)
            }
        }
        val usable = files.filter { engine.canRead(it) }
        val skipped = files - usable.toSet()
        // حفظها ملاحظة (مع نص المستندات) إن كان «حفظ» مفعّلاً
        var section: Section? = null
        if (saveMode) {
            val docText = usable.mapNotNull { a -> a.text?.let { "«${a.name}»: ${it.take(1500)}" } }.joinToString("\n")
            val noteText = if (docText.isEmpty()) shown else "$shown\n$docText"
            section = (if (engine !is BasicEngine) runCatching { engine.classify(noteText, sections) }.getOrNull() else null)
                ?: Classifier.classify(noteText, sections)
            val nid = io { repo.addNote(noteText, section.id, convId) }
            relateLater(Note(nid, noteText, section.id, convId, System.currentTimeMillis()))
        }
        val warning = if (skipped.isEmpty()) "" else
            "⚠️ ${engine.name} لا يقرأ: " + skipped.joinToString("، ") { "${it.name} (${it.label})" } +
                ". الصور وملفات PDF يقرؤها Gemini وClaude، والصوت والفيديو يقرؤهما Gemini."
        if (usable.isEmpty() && text.isBlank()) {
            messages += io { repo.addMessage(convId, "assistant", warning.ifEmpty { "لم أجد ما أقرؤه." }) }
            return
        }
        status = "يقرأ ${usable.size} ملف…"
        answer(
            convId, text.ifBlank { "اقرأ المرفق وأخبرني بما فيه باختصار." }, section, emptyList(),
            if (online) mind(text, convId) else "", usable, prefix = warning,
        )
        extractPending()
    }

    private suspend fun answer(
        convId: Long, text: String, section: Section?, memory: List<Note>, overview: String = "",
        files: List<Attachment> = emptyList(), prefix: String = "",
    ) {
        val local = engine !is BasicEngine
        val where = if (online) "عبر الإنترنت" else "على هاتفك"
        if (local) status = "يفكر $where…"
        val reply = try {
            engine.reply(messages.toList(), memory, text, section, overview, files)
        } catch (e: Throwable) {
            // إن فشل النموذج (ذاكرة لا تكفي أو ملف تالف) لا تضيع الملاحظة
            BasicEngine().reply(messages.toList(), memory, text, section, overview) +
                "\n\n⚠️ تعذّر تشغيل النموذج: ${e.message ?: e.javaClass.simpleName}"
        }
        val body = if (prefix.isEmpty()) reply else "$prefix\n\n$reply"
        val tagged = if (local && section != null) "$body\n\n— حُفظت في ${section.icon} ${section.name}" else body
        messages += io { repo.addMessage(convId, "assistant", tagged) }
        summarizeLater(convId, minNew = 6)
        learnLater(convId, text, reply)
    }

    /** بحث في كل الملاحظات: بالمعنى (إن توفر نموذج الفهم) وبالكلمات معاً، الأقرب أولاً. */
    private suspend fun searchNotes(text: String, k: Int): List<Note> {
        val all = io { repo.notes() }
        val e = embedder
        val qv = if (e != null) runCatching { withContext(Dispatchers.Default) { e.embed(text) } }.getOrNull() else null
        val byMeaning = if (qv != null) io { Semantic.recall(repo.vectors(), all, qv, limit = k, min = 0.25f) } else emptyList()
        val byWords = Recall.find(all, text, k)
        return (byMeaning + byWords).distinctBy { it.id }.take(k)
    }

    /**
     * ما يُعطى للذكاء عند السؤال: عدد الملاحظات في كل قسم، ثم نتائج البحث في ملاحظاته
     * (أو ملاحظات القسم إن ذُكر باسمه). [k] عدد النتائج: كبير لـ Gemini، وصغير للنموذج على الهاتف.
     */
    private suspend fun overview(text: String, k: Int): String {
        val found = searchNotes(text, k)
        return io {
            val all = repo.sections()
            val notes = repo.notes().asReversed()
            val t = Arabic.normalize(text)
            val focus = all.filter { Arabic.normalize(it.name).let { n -> n.length >= 2 && t.contains(n) } }
                .flatMap { f -> all.filter { it.id == f.id || isUnder(it, f, all) } }.map { it.id }.toSet()
            val shown = when {
                focus.isNotEmpty() -> notes.filter { it.sectionId in focus }.take(k * 2)
                found.isNotEmpty() -> found
                else -> notes.take(k)
            }
            val big = k >= 10
            val limit = if (big) 20_000 else 650
            val per = if (big) 400 else 100
            val fmt = java.text.SimpleDateFormat("d MMM", java.util.Locale("ar"))
            buildString {
                append("عدد الملاحظات: ${notes.size}. الأقسام:\n")
                all.forEach { append("- ").append(it.path(all)).append(": ").append(it.count).append('\n') }
                if (shown.isEmpty()) { append("لا ملاحظات بعد."); return@buildString }
                append(
                    when {
                        focus.isNotEmpty() -> "ملاحظات القسم المذكور (الأحدث أولاً):\n"
                        found.isNotEmpty() -> "أقرب الملاحظات لكلامه (من بحث في كل ملاحظاته):\n"
                        else -> "أحدث الملاحظات:\n"
                    },
                )
                for (n in shown) {
                    val sec = all.firstOrNull { it.id == n.sectionId }?.name ?: ""
                    val line = "- [$sec] (${fmt.format(java.util.Date(n.time))}) ${n.text.replace(Regex("\\s+"), " ").take(per)}\n"
                    if (length + line.length > limit) { append("…ونتائج أخرى لم تُعرض."); break }
                    append(line)
                }
            }
        }
    }

    private var extractJob: Job? = null

    /**
     * يستخرج في الخلفية محتوى الملفات المحفوظة التي لم يُستخرج محتواها بعد (صور، PDF، صوت)،
     * ليصير جزءاً من عقله يراه الذكاء في كل رد ولو تغيّر الذكاء أو حُذف الملف.
     */
    fun extractPending() {
        if (extractJob?.isActive == true) return
        extractJob = scope.launch {
            val todo = io { repo.files().filter { it.content == null } }
            for (row in todo) {
                val f = java.io.File(row.path)
                if (!f.exists()) continue
                val a = Attachment(row.name, row.mime, io { f.readBytes() }, null)
                if (!engine.canRead(a)) continue
                val content = runCatching { engine.extract(a) }.getOrNull() ?: continue
                io { repo.setFileContent(row.id, content) }
            }
        }
    }

    // ================= العقل الشامل =================

    /** كل وحدات التطبيق مسجّلة هنا؛ الوحدات القادمة (مشاريع، مهام…) تُسجَّل بموصل جديد فقط. */
    private val brain = BrainRegistry().apply {
        register(NotesConnector(repo))
        register(ChatConnector(repo))
        register(FilesConnector(repo))
        register(SummariesConnector(repo))
        register(EpisodesConnector(repo))
        register(MemoryConnector(repo))
        register(InsightsConnector(repo))
        val dfmt = java.text.SimpleDateFormat("d MMM yyyy", java.util.Locale("ar"))
        register(ProjectsConnector(repo) { dfmt.format(java.util.Date(it)) })
        register(TasksConnector(repo) { dfmt.format(java.util.Date(it)) })
        register(PrefsConnector { describeApp() })
    }

    /** حال التطبيق كما يراه الذكاء. */
    private fun describeApp(): String = buildString {
        append("يرد عليه الآن: ${engine.name}. ")
        append("حفظ رسائله ملاحظاتٍ: ${if (saveMode) "مفعّل" else "متوقف"}. ")
        append("نموذج الفهم بالمعنى: ${if (embedReady) "مثبّت" else "غير مثبّت"}. ")
        append("عدد المحادثات: ${conversations.size}. عدد الأقسام: ${sections.size}. ")
        append("النماذج على الهاتف: ${installed.joinToString("، ") { it.label }.ifEmpty { "لا شيء" }}.")
    }

    /**
     * ما يُعطى للذكاء على الإنترنت من العقل الشامل: بحث هجين في كل بيانات التطبيق (كلمات + معنى + زمن + روابط).
     * إن اتسعت كل البيانات للحد أُعطيت كلها (جزء ثابت يُخزَّن مؤقتاً)، وإلا الأكثر صلة والأحدث.
     * المحادثة الحالية لا تُكرَّر هنا لأنها تُرسل كاملة في سجل الحوار.
     */
    private suspend fun mind(text: String, currentConv: Long): String {
        val items = withContext(Dispatchers.IO) { brain.loadAll() }.filter { !(it.type == KType.CHAT && "conv:$currentConv" in it.links) }
        val vectors = io { repo.vectors() }
        val e = embedder
        val qv = if (e != null) runCatching { withContext(Dispatchers.Default) { e.embed(text) } }.getOrNull() else null
        val fmt = java.text.SimpleDateFormat("d MMM yyyy", java.util.Locale("ar"))
        val ctx = withContext(Dispatchers.Default) {
            val results = Retriever(items) { it.key.takeIf { k -> k.startsWith("note:") }?.removePrefix("note:")?.toLongOrNull()?.let { id -> vectors[id] } }
                .search(text, System.currentTimeMillis(), limit = 25, queryVector = qv)
            ContextBuilder.build(items, results, budget = BRAIN_BUDGET) { fmt.format(java.util.Date(it)) }
        }
        val standing = MemoryLogic.standing(io { repo.memories() })
        return ctx.stable + Persona.SPLIT + listOf(standing, ctx.volatile).filter { it.isNotBlank() }.joinToString("\n\n")
    }

    /** عدد نتائج البحث بحسب الذكاء: Gemini يتسع لكثير، والنموذج على الهاتف لقليل. */
    private fun searchK() = if (online || engine is BasicEngine) 25 else 5

    // ================= الحفظ =================

    private val uiPrefs = models.ctx.getSharedPreferences("ui", android.content.Context.MODE_PRIVATE)

    /** هل تُحفظ رسائلي ملاحظاتٍ تلقائياً؟ (زر «حفظ» في صندوق الكتابة) */
    var saveMode by mutableStateOf(uiPrefs.getBoolean("save_mode", true))
        private set

    fun toggleSaveMode() { saveMode = !saveMode; uiPrefs.edit().putBoolean("save_mode", saveMode).apply() }

    /** هل حُفظت هذه الرسالة ملاحظة؟ */
    fun isSaved(m: Msg) = allNotes.any { it.convId == m.convId && it.text == m.text }

    /** حفظ رسالة لم تُحفظ، أو إلغاء حفظ رسالة محفوظة (تُحذف ملاحظتها فقط، وتبقى الرسالة). */
    fun toggleSaved(m: Msg) {
        if (m.role != "user") return
        scope.launch {
            val existing = io { repo.findNote(m.convId, m.text) }
            if (existing != null) {
                io { repo.deleteNote(existing) }
            } else {
                val smart = engine !is BasicEngine
                val section = (if (smart) runCatching { engine.classify(m.text, sections) }.getOrNull() else null)
                    ?: Classifier.classify(m.text, sections)
                val nid = io { repo.addNote(m.text, section.id, m.convId) }
                embedder?.let { e ->
                    runCatching { withContext(Dispatchers.Default) { e.embed(m.text) } }.getOrNull()?.let { v -> io { repo.saveVector(nid, v) } }
                }
                relateLater(Note(nid, m.text, section.id, m.convId, System.currentTimeMillis()))
            }
            refresh()
        }
    }

    // ================= ربط الملاحظات بالذكاء =================

    /** أقرب الملاحظات للملاحظة (بالمعنى إن أمكن، وإلا بالكلمات، وإلا الأحدث من قسمها). */
    private suspend fun candidatesFor(note: Note): List<Note> = io {
        val others = repo.notes().filter { it.id != note.id }
        if (others.isEmpty()) return@io emptyList()
        val vectors = repo.vectors()
        val v = vectors[note.id]
        val byMeaning = if (v != null) Semantic.recall(vectors, others, v, limit = 8, min = 0.3f) else emptyList()
        byMeaning.ifEmpty { Recall.find(others, note.text, 8) }
            .ifEmpty { others.filter { it.sectionId == note.sectionId }.takeLast(6) }
    }

    /** يسأل الذكاء عن روابط الملاحظة ويحفظ ما أكده. */
    private suspend fun relateNote(note: Note): Int {
        val cands = candidatesFor(note)
        val found = if (cands.isEmpty()) emptyList() else engine.relate(note, cands)
        io {
            found.forEach { repo.addRelation(it) }
            repo.markLinked(note.id)
        }
        return found.size
    }

    /** ربط الملاحظة الجديدة في الخلفية بعد ظهور الرد (لا يؤخر المحادثة). */
    private fun relateLater(note: Note) {
        if (engine is BasicEngine) return
        scope.launch {
            runCatching { relateNote(note) }
            refresh()
        }
    }

    /** يمر على الملاحظات التي لم يفحصها الذكاء بعد ويربطها. */
    fun linkOld() {
        if (linkJob?.isActive == true) return
        if (engine is BasicEngine) { linkStatus = "اختر ذكاءً (Gemini أو نموذجاً على الهاتف) أولاً."; return }
        linkJob = scope.launch {
            val todo = io { repo.unlinkedNotes() }.take(300)
            if (todo.isEmpty()) { linkStatus = "كل الملاحظات مربوطة ✓"; return@launch }
            var made = 0
            for ((i, n) in todo.withIndex()) {
                linkStatus = "يربط ملاحظاتك ${i + 1} من ${todo.size}… (وُجد $made رابطاً)"
                try { made += relateNote(n) } catch (e: Throwable) {
                    linkStatus = "توقف الربط: ${e.message ?: "خطأ"}. اضغط مرة أخرى لتكمل من حيث توقف."
                    refresh(); return@launch
                }
                if (i % 5 == 4) refresh()
            }
            refresh()
            linkStatus = "انتهى الربط ✓ (وُجد $made رابطاً)"
        }
    }

    fun stopLinking() { linkJob?.cancel(); linkStatus = "أُوقف الربط. اضغط مرة أخرى لتكمل." }

    /** الملاحظات المرتبطة بملاحظة، مع سبب كل ربط. */
    fun relatedTo(noteId: Long): List<Pair<Note, String>> = relations.mapNotNull { r ->
        val other = when (noteId) { r.a -> r.b; r.b -> r.a; else -> return@mapNotNull null }
        allNotes.firstOrNull { it.id == other }?.let { it to r.why }
    }

    // ================= أوامر الذكاء =================

    /** أوامر تنتظر موافقة المستخدم، مربوطة برسالة الذكاء التي تعرضها. */
    val pending = mutableStateMapOf<Long, List<Planned>>()

    /** طلب فتح كتاب (من أمر «افتح كتاب…»). */
    var openBookRequest by mutableStateOf<Long?>(null)

    private suspend fun proposeActions(convId: Long, acts: List<AppAction>) {
        val all = sections
        val notes = io { repo.notes() }
        val planned = mutableListOf<Planned>()
        val problems = mutableListOf<String>()
        for (a in acts) {
            try {
                resolve(a, all, notes)?.let { planned += it } ?: problems.add("لم أفهم أحد الأوامر (${a.type}).")
            } catch (e: IllegalArgumentException) { problems += e.message ?: "أمر غير صالح." }
        }
        val body = buildString {
            if (planned.isNotEmpty()) {
                append("سأنفّذ ما يلي بعد موافقتك:")
                planned.forEach { append("\n• ").append(it.describe) }
            }
            if (problems.isNotEmpty()) {
                if (isNotEmpty()) append("\n\n")
                append("⚠️ ").append(problems.joinToString("\n⚠️ "))
            }
        }
        val msg = io { repo.addMessage(convId, "assistant", body) }
        messages += msg
        if (planned.isNotEmpty()) pending[msg.id] = planned
    }

    fun runPending(msgId: Long) {
        if (busy) return
        val list = pending.remove(msgId) ?: return
        busy = true
        scope.launch {
            try {
                val results = list.map { p ->
                    try { "✓ " + p.run() } catch (e: Throwable) { "✗ ${p.describe}: ${e.message ?: "تعذّر التنفيذ"}" }
                }
                val cid = messages.firstOrNull { it.id == msgId }?.convId ?: convId
                messages += io { repo.addMessage(cid, "assistant", results.joinToString("\n")) }
            } finally {
                busy = false
                status = ""
                refresh()
            }
        }
    }

    fun cancelPending(msgId: Long) {
        if (pending.remove(msgId) == null) return
        val cid = messages.firstOrNull { it.id == msgId }?.convId ?: convId
        scope.launch { messages += io { repo.addMessage(cid, "assistant", "أُلغي، لم يتغير شيء.") } }
    }

    private fun fail(msg: String): Nothing = throw IllegalArgumentException(msg)

    private fun findSection(name: String, all: List<Section>): Section? {
        val q = Arabic.normalize(name.substringAfterLast("←").substringAfterLast(">").trim())
        if (q.isEmpty()) return null
        fun n(s: Section) = Arabic.normalize(s.name)
        return all.firstOrNull { n(it) == q }
            ?: all.firstOrNull { n(it).removePrefix("ال") == q.removePrefix("ال") }
            ?: all.firstOrNull { n(it).length >= 2 && (n(it).contains(q) || q.contains(n(it))) }
    }

    private fun need(name: String, all: List<Section>): Section =
        findSection(name, all) ?: fail("لم أجد قسماً اسمه «$name».")

    private fun isUnder(s: Section, ancestor: Section, all: List<Section>): Boolean {
        var p = s.parentId
        var guard = 0
        while (p != 0L && guard++ < 20) {
            if (p == ancestor.id) return true
            p = all.firstOrNull { it.id == p }?.parentId ?: return false
        }
        return false
    }

    /** أنسب ملاحظة لكلمات الطلب (بحث العقل نفسه)، أو null. */
    private fun bestNote(query: String, notes: List<Note>): Note? {
        if (query.isBlank()) return null
        val items = notes.map { KItem("note:${it.id}", KType.NOTE, "", it.text, it.time) }
        val key = Retriever(items).search(query, System.currentTimeMillis(), limit = 1).firstOrNull()?.item?.key ?: return null
        return notes.firstOrNull { "note:${it.id}" == key }
    }

    private fun matchNotes(query: String, notes: List<Note>): List<Note> {
        val q = Arabic.normalize(query.trim())
        if (q.isEmpty()) return notes
        val q2 = q.removePrefix("ال")
        return notes.filter { Arabic.normalize(it.text).let { t -> t.contains(q) || (q2.length >= 2 && t.contains(q2)) } }
    }

    /** يتحقق من الأمر ويجهّز وصفه وتنفيذه؛ يرمي رسالة عربية إن كان غير صالح. */
    private fun resolve(a: AppAction, all: List<Section>, notes: List<Note>): Planned? {
        val ctx = models.ctx
        return when (a.type) {
            "create_section" -> {
                val name = a["name"].ifBlank { fail("لم يُذكر اسم القسم الجديد.") }
                val parent = a["parent"].takeIf { it.isNotBlank() }?.let { need(it, all) }
                if (all.any { Arabic.normalize(it.name) == Arabic.normalize(name) && it.parentId == (parent?.id ?: 0L) })
                    fail("يوجد قسم اسمه «$name» في المكان نفسه.")
                Planned("إنشاء قسم «$name»" + (parent?.let { " تحت «${it.path(all)}»" } ?: "")) {
                    io { repo.addSection(name, "📘", parent?.id ?: 0L) }; "أُنشئ قسم «$name»"
                }
            }
            "rename_section" -> {
                val s = need(a["section"], all)
                val new = a["new_name"].ifBlank { fail("لم يُذكر الاسم الجديد.") }
                Planned("تغيير اسم «${s.path(all)}» إلى «$new»") { io { repo.renameSection(s.id, new) }; "صار اسمه «$new»" }
            }
            "delete_section" -> {
                val s = need(a["section"], all)
                if (all.size <= 1) fail("لا يمكن حذف القسم الوحيد.")
                val target = a["move_to"].takeIf { it.isNotBlank() }?.let { need(it, all) }
                    ?: all.firstOrNull { it.id == s.parentId }
                    ?: all.firstOrNull { it.name == "تفكير" && it.id != s.id }
                    ?: all.first { it.id != s.id }
                if (target.id == s.id) fail("لا يمكن نقل ملاحظات القسم إليه نفسه.")
                val count = notes.count { it.sectionId == s.id }
                val kids = all.count { it.parentId == s.id }
                Planned(
                    "حذف قسم «${s.path(all)}»، وتنتقل ملاحظاته ($count) إلى «${target.path(all)}»" +
                        (if (kids > 0) "، وأقسامه الفرعية ($kids) إلى القسم الأعلى" else ""),
                ) { io { repo.deleteSection(s.id, target.id, s.parentId) }; "حُذف قسم «${s.name}»" }
            }
            "move_section" -> {
                val s = need(a["section"], all)
                val parent = a["parent"].takeIf { it.isNotBlank() }?.let { need(it, all) }
                if (parent != null && (parent.id == s.id || isUnder(parent, s, all))) fail("لا يمكن وضع قسم تحت نفسه أو تحت أحد فروعه.")
                Planned(if (parent == null) "جعل «${s.name}» قسماً رئيسياً" else "نقل قسم «${s.name}» تحت «${parent.path(all)}»") {
                    io { repo.setParent(s.id, parent?.id ?: 0L) }; "نُقل قسم «${s.name}»"
                }
            }
            "move_notes" -> {
                val to = need(a["to"], all)
                val from = a["from"].takeIf { it.isNotBlank() }?.let { need(it, all) }
                if (a["query"].isBlank() && from == null) fail("حدّد أي الملاحظات تُنقل (كلمة فيها أو قسمها).")
                val ns = matchNotes(a["query"], notes.filter { (from == null || it.sectionId == from.id) && it.sectionId != to.id })
                if (ns.isEmpty()) fail("لم أجد ملاحظات تطابق «${a["query"].ifBlank { from?.name.orEmpty() }}».")
                Planned("نقل ${ns.size} ملاحظة" + (if (a["query"].isNotBlank()) " فيها «${a["query"]}»" else "") +
                    (from?.let { " من «${it.name}»" } ?: "") + " إلى «${to.path(all)}»") {
                    io { repo.moveNotes(ns.map { it.id }, to.id) }; "نُقلت ${ns.size} ملاحظة إلى «${to.name}»"
                }
            }
            "delete_notes" -> {
                // لا حذف جماعي بلا كلمة محددة، حمايةً للملاحظات
                val q = a["query"].ifBlank { fail("حدّد كلمة في الملاحظات التي تريد حذفها.") }
                val sec = a["section"].takeIf { it.isNotBlank() }?.let { need(it, all) }
                val ns = matchNotes(q, notes.filter { sec == null || it.sectionId == sec.id })
                if (ns.isEmpty()) fail("لم أجد ملاحظات فيها «$q».")
                val preview = ns.take(2).joinToString("، ") { "«${it.text.take(30)}»" }
                Planned("حذف ${ns.size} ملاحظة نهائياً فيها «$q» (مثل $preview)") {
                    io { repo.deleteNotes(ns.map { it.id }) }; "حُذفت ${ns.size} ملاحظة"
                }
            }
            "summarize_section" -> {
                val s = need(a["section"], all)
                Planned("تلخيص كتاب «${s.path(all)}»") { summarize(s) ?: "لُخّص كتاب «${s.name}»، افتحه لترى الملخص على غلافه" }
            }
            "open_book" -> {
                val s = need(a["section"], all)
                Planned("فتح كتاب «${s.path(all)}»") { openBookRequest = s.id; "فُتح كتاب «${s.name}»" }
            }
            "backup_now" -> Planned("حفظ نسخة احتياطية الآن") {
                io { Backup(ctx).runNow() }; "حُفظت النسخة الاحتياطية في مجلدها"
            }
            "bubble" -> {
                val on = when (a["on"].lowercase()) { "true", "نعم" -> true; "false", "لا" -> false; else -> null }
                val color = bubbleColor(a["color"])
                val size = when {
                    a["size"].isBlank() -> null
                    Arabic.normalize(a["size"]).contains("صغير") -> 24f
                    Arabic.normalize(a["size"]).contains("كبير") -> 64f
                    Arabic.normalize(a["size"]).contains("متوسط") -> 40f
                    else -> a["size"].filter { it.isDigit() }.toFloatOrNull()?.coerceIn(20f, 80f)
                }
                if (on == null && color == null && size == null) fail("لم أفهم ما تريد تغييره في الكرة.")
                val parts = listOfNotNull(
                    on?.let { if (it) "تشغيل الكرة العائمة" else "إيقاف الكرة العائمة" },
                    color?.let { "لونها ${a["color"]}" }, size?.let { "حجمها ${a["size"]}" },
                )
                Planned(parts.joinToString("، ")) {
                    val bp = BubblePrefs(ctx)
                    color?.let { bp.color = it }
                    size?.let { bp.size = it }
                    when (on) {
                        true -> if (!Settings.canDrawOverlays(ctx)) return@Planned "الكرة تحتاج إذن «الظهور فوق التطبيقات»؛ فعّلها مرة من صفحة النماذج"
                            else { bp.enabled = true; FloatingService.start(ctx) }
                        false -> { bp.enabled = false; FloatingService.stop(ctx) }
                        null -> if (bp.enabled && Settings.canDrawOverlays(ctx)) FloatingService.start(ctx)
                    }
                    "عُدّلت الكرة العائمة"
                }
            }
            "create_note" -> {
                val text = a["text"].ifBlank { fail("لم يُذكر نص الملاحظة.") }
                val sec = a["section"].takeIf { it.isNotBlank() }?.let { need(it, all) }
                Planned("إنشاء ملاحظة: «${text.take(80)}»" + (sec?.let { " في «${it.path(all)}»" } ?: "")) {
                    val section = sec ?: ((if (engine !is BasicEngine) runCatching { engine.classify(text, sections) }.getOrNull() else null)
                        ?: Classifier.classify(text, sections))
                    val nid = io { repo.addNote(text, section.id, convId) }
                    embedder?.let { e -> runCatching { withContext(Dispatchers.Default) { e.embed(text) } }.getOrNull()?.let { v -> io { repo.saveVector(nid, v) } } }
                    relateLater(Note(nid, text, section.id, convId, System.currentTimeMillis()))
                    "حُفظت الملاحظة في «${section.name}»"
                }
            }
            "edit_note" -> {
                val newText = a["new_text"].ifBlank { fail("لم يُذكر النص الجديد.") }
                val target = bestNote(a["query"], notes) ?: fail("لم أجد ملاحظة فيها «${a["query"]}».")
                Planned("تعديل ملاحظة «${target.text.take(50)}» إلى «${newText.take(80)}» (تُحفظ النسخة القديمة)") {
                    updateNote(target.id, newText).join(); "عُدّلت الملاحظة، والنسخة القديمة محفوظة في سجلها"
                }
            }
            "link_notes" -> {
                val na = bestNote(a["a"], notes) ?: fail("لم أجد ملاحظة فيها «${a["a"]}».")
                val nb = bestNote(a["b"], notes.filter { it.id != na.id }) ?: fail("لم أجد ملاحظة فيها «${a["b"]}».")
                val why = "${Db.USER_LINK}: " + a["why"].ifBlank { "ربطتهما بنفسك" }
                Planned("ربط «${na.text.take(40)}» بـ«${nb.text.take(40)}» — $why") {
                    io { repo.addRelation(Relation(na.id, nb.id, why)) }; "رُبطت الملاحظتان"
                }
            }
            "link_all" -> Planned("ربط ملاحظاتي القديمة بالذكاء (في الخلفية)") { linkOld(); "بدأ الربط؛ تابع التقدم في صفحة النماذج" }
            "report" -> {
                val topic = a["topic"].ifBlank { fail("حدّد موضوع التقرير.") }
                if (!online) fail("كتابة التقارير تحتاج Gemini أو Claude.")
                Planned("كتابة تقرير عن «$topic» من كل ما في التطبيق") {
                    status = "يكتب التقرير…"
                    val ctx = mind(topic, convId).replace(Persona.SPLIT, "\n\n")
                    val report = engine.complete(REPORT_SYSTEM, "موضوع التقرير: $topic\n\nما في التطبيق:\n$ctx")
                        ?: fail("لم يكتب الذكاء التقرير، جرّب مرة أخرى.")
                    "التقرير:\n\n$report"
                }
            }
            "rename_conversation" -> {
                val title = a["title"].ifBlank { fail("لم يُذكر العنوان الجديد.") }
                val cid = convId.takeIf { it != 0L } ?: fail("لا توجد محادثة حالية.")
                Planned("تسمية هذه المحادثة «$title»") { io { repo.renameConversation(cid, title) }; "سُمّيت المحادثة «$title»" }
            }
            "remember" -> {
                val text = a["text"].ifBlank { fail("لم يُذكر ما يُتذكر.") }
                val kind = MemKind.of(a["kind"])
                Planned("تذكّر (${kind.label}): $text") {
                    io { repo.addMemory(kind.id, a["subject"], text, "user") }; "سأتذكر ذلك"
                }
            }
            "forget" -> {
                val q = Arabic.normalize(a["query"].trim())
                if (q.length < 2) fail("حدّد ما أنساه.")
                val hits = memories.filter { Arabic.normalize(it.text + " " + it.subject).contains(q) }
                if (hits.isEmpty()) fail("لا أتذكر شيئاً فيه «${a["query"]}».")
                Planned("نسيان ${hits.size} من الذكريات (مثل: ${hits.first().text.take(40)})") {
                    io { hits.forEach { repo.deleteMemory(it.id) } }; "نسيت ${hits.size}"
                }
            }
            "create_project" -> {
                val name = a["name"].ifBlank { fail("لم يُذكر اسم المشروع.") }
                if (findProject(name)?.let { Arabic.normalize(it.name) == Arabic.normalize(name) } == true) fail("يوجد مشروع اسمه «$name».")
                Planned("إنشاء مشروع «$name»" + (a["description"].takeIf { it.isNotBlank() }?.let { ": $it" } ?: "")) {
                    io { repo.addProject(name, a["description"]) }; "أُنشئ مشروع «$name»"
                }
            }
            "add_task" -> {
                val title = a["title"].ifBlank { fail("لم يُذكر عنوان المهمة.") }
                // المشروع قد يُنشأ في الأمر نفسه، فيُبحث عنه عند التنفيذ
                val pname = a["project"]
                val due = parseDue(a["due"])
                val dueTxt = if (due > 0) " موعدها ${java.text.SimpleDateFormat("d MMM", java.util.Locale("ar")).format(java.util.Date(due))}" else ""
                Planned("إضافة مهمة «$title»" + (if (pname.isNotBlank()) " إلى مشروع «$pname»" else " (مستقلة)") + dueTxt) {
                    val pid = if (pname.isBlank()) 0L else (io { repo.projects() }.firstOrNull { p ->
                        Arabic.normalize(p.name).let { n -> n == Arabic.normalize(pname) || n.contains(Arabic.normalize(pname)) || Arabic.normalize(pname).contains(n) }
                    }?.id ?: fail("لم أجد مشروعاً اسمه «$pname»."))
                    io { repo.addTask(title, pid, due) }; "أُضيفت مهمة «$title»"
                }
            }
            "set_task_status" -> {
                val t = findTask(a["task"]) ?: fail("لم أجد مهمة فيها «${a["task"]}».")
                val st = a["status"].lowercase().takeIf { it in setOf("todo", "doing", "done") } ?: "done"
                Planned("جعل مهمة «${t.title}» ${statusAr(st)}") { io { repo.setTaskStatus(t.id, st) }; "صارت مهمة «${t.title}» ${statusAr(st)}" }
            }
            "set_project_status" -> {
                val p = findProject(a["project"]) ?: fail("لم أجد مشروعاً اسمه «${a["project"]}».")
                val st = a["status"].lowercase().takeIf { it in setOf("active", "done", "archived") } ?: "done"
                Planned("جعل مشروع «${p.name}» ${statusAr(st)}") { io { repo.updateProject(p.id, status = st) }; "صار مشروع «${p.name}» ${statusAr(st)}" }
            }
            "link_to_project" -> {
                val p = findProject(a["project"]) ?: fail("لم أجد مشروعاً اسمه «${a["project"]}».")
                if (a["what"].lowercase().startsWith("conv")) {
                    val cid = convId.takeIf { it != 0L } ?: fail("لا توجد محادثة حالية لربطها.")
                    Planned("ربط هذه المحادثة بمشروع «${p.name}»") { io { repo.linkToProject(p.id, "conv:$cid") }; "رُبطت المحادثة بمشروع «${p.name}»" }
                } else {
                    val q = a["query"].ifBlank { fail("حدّد كلمة في الملاحظات التي تُربط.") }
                    val ns = matchNotes(q, notes)
                    if (ns.isEmpty()) fail("لم أجد ملاحظات فيها «$q».")
                    Planned("ربط ${ns.size} ملاحظة فيها «$q» بمشروع «${p.name}»") {
                        io { ns.forEach { repo.linkToProject(p.id, "note:${it.id}") } }; "رُبطت ${ns.size} ملاحظة بمشروع «${p.name}»"
                    }
                }
            }
            "switch_ai" -> {
                val t = Arabic.normalize(a["target"])
                when {
                    t.contains("claude") || t.contains("كلود") -> {
                        if (models.claudeKey.isBlank()) fail("أضف مفتاح Claude أولاً من صفحة النماذج.")
                        Planned("استخدام Claude 🌐 للرد") { useClaude(); "صار Claude هو من يرد" }
                    }
                    t.contains("gemini") || t.contains("جيمين") || t.contains("جمني") -> {
                        if (models.geminiKey.isBlank()) fail("أضف مفتاح Gemini أولاً من صفحة النماذج.")
                        Planned("استخدام Gemini 🌐 للرد") { useGemini(); "صار Gemini هو من يرد" }
                    }
                    t.contains("basic") || t.contains("اساسي") || t.contains("بلا") ->
                        Planned("استخدام الوضع الأساسي (بلا نموذج)") { useModel(null); "صار الوضع الأساسي" }
                    else -> {
                        val m = installed.firstOrNull { Arabic.normalize(it.label).contains(t) || t.contains(Arabic.normalize(it.label)) }
                            ?: installed.firstOrNull { t.isNotEmpty() && Arabic.normalize(it.label).replace(" ", "").contains(t.replace(" ", "")) }
                            ?: fail("لم أجد نموذجاً مثبّتاً اسمه «${a["target"]}».")
                        Planned("استخدام ${m.label} للرد") { useModel(m); "صار ${m.label} هو من يرد" }
                    }
                }
            }
            else -> null
        }
    }

    private fun bubbleColor(name: String): Int? {
        val n = Arabic.normalize(name)
        if (n.isBlank()) return null
        return when {
            n.contains("بنفسج") -> 0xFF8B6CFF.toInt()
            n.contains("زرق") -> 0xFF4FA3FF.toInt()
            n.contains("فيروز") -> 0xFF38A89A.toInt()
            n.contains("خضر") -> 0xFF4CD17F.toInt()
            n.contains("برتقال") -> 0xFFFFB547.toInt()
            n.contains("حمر") || n.contains("مرجان") -> 0xFFFF7A6B.toInt()
            n.contains("ورد") -> 0xFFFF7AB6.toInt()
            n.contains("بيض") -> 0xFFD7DCEB.toInt()
            n.contains("رماد") -> 0xFF5E6A85.toInt()
            else -> null
        }
    }

    /** هل يمكن تعديل هذه الرسالة؟ (آخر رسالة كتبها المستخدم فقط) */
    fun isLastUser(m: Msg) = m.role == "user" && messages.lastOrNull { it.role == "user" }?.id == m.id

    /**
     * تعديل آخر رسالة: يُحدَّث نصها ونص ملاحظتها، ويُعاد تصنيفها وفهمها،
     * ويُحذف الرد القديم ويكتب الذكاء رداً جديداً.
     */
    fun editLast(raw: String) {
        val text = raw.trim()
        val idx = messages.indexOfLast { it.role == "user" }
        if (text.isEmpty() || busy || idx < 0) return
        val old = messages[idx]
        if (old.text == text) return
        busy = true
        scope.launch {
            try {
                val after = messages.drop(idx + 1)
                io { after.forEach { repo.deleteMessage(it.id) }; repo.updateMessage(old.id, text) }
                while (messages.size > idx + 1) messages.removeAt(messages.lastIndex)
                messages[idx] = old.copy(text = text)

                val noteId = io { repo.findNote(old.convId, old.text) }
                val local = engine !is BasicEngine
                if (local) status = "يعيد تصنيف ملاحظتك…"
                val section = (if (local) runCatching { engine.classify(text, sections) }.getOrNull() else null)
                    ?: Classifier.classify(text, sections)
                val e = embedder
                val qv = if (e != null) runCatching { withContext(Dispatchers.Default) { e.embed(text) } }.getOrNull() else null
                val memory = io {
                    val all = repo.notes().filter { it.id != noteId }
                    if (qv != null) Semantic.recall(repo.vectors(), all, qv).ifEmpty { Recall.find(all, text) }
                    else Recall.find(all, text)
                }
                val nid = if (noteId != null) { io { repo.updateNote(noteId, text, section.id) }; noteId }
                else io { repo.addNote(text, section.id, old.convId) }
                if (qv != null) io { repo.saveVector(nid, qv) }
                answer(old.convId, text, section, memory)
                relateLater(Note(nid, text, section.id, old.convId, System.currentTimeMillis()))
            } finally {
                busy = false
                status = ""
                refresh()
            }
        }
    }

    /** تعديل ملاحظة من الكتاب (يبقى قسمها كما هو). */
    fun updateNote(noteId: Long, raw: String): Job {
        val text = raw.trim()
        if (text.isEmpty()) return Job().apply { complete() }
        return scope.launch {
            io { repo.updateNote(noteId, text) }
            embedder?.let { e ->
                runCatching { withContext(Dispatchers.Default) { e.embed(text) } }.getOrNull()?.let { v -> io { repo.saveVector(noteId, v) } }
            }
            refresh()
            allNotes.firstOrNull { it.id == noteId }?.let { relateLater(it) }
        }
    }

    /** تلخيص كتاب بالنموذج المحلي وحفظ الملخص. يعيد رسالة خطأ أو null. */
    suspend fun summarize(section: Section): String? {
        if (engine is BasicEngine) return "اختر نموذجاً من «النماذج» ليلخّص لك الكتاب."
        val notes = notesOf(section.id)
        if (notes.isEmpty()) return "الكتاب فارغ."
        return try {
            val text = engine.summarize(section, notes) ?: return "لم يكتب النموذج ملخصاً، جرّب مرة أخرى."
            io { repo.setSummary(section.id, text, notes.size) }
            refresh().join()
            null
        } catch (e: Throwable) { "تعذّر التلخيص: ${e.message ?: e.javaClass.simpleName}" }
    }

    suspend fun notesOf(sectionId: Long): List<Note> = io { repo.notes(sectionId) }

    fun addSection(name: String, icon: String, parentId: Long = 0) = scope.launch {
        io { repo.addSection(name.trim(), icon.trim().ifEmpty { "📘" }, parentId) }
        refresh()
    }

    fun moveNote(noteId: Long, sectionId: Long) = scope.launch { io { repo.moveNote(noteId, sectionId) }; refresh() }
    fun deleteNote(noteId: Long) = scope.launch { io { repo.deleteNote(noteId) }; refresh() }

    private suspend fun <T> io(block: () -> T): T = withContext(Dispatchers.IO) { block() }

    companion object {
        const val GEMINI = "gemini"
        const val CLAUDE = "claude"
        /** الحد الأقصى (بالأحرف) لما يُعطى للذكاء على الإنترنت من العقل في كل رسالة. */
        const val BRAIN_BUDGET = 120_000
    }
}

/** أمر جاهز للتنفيذ بعد موافقة المستخدم: وصفه بالعربية، وتنفيذه (يعيد نص النتيجة). */
class Planned(val describe: String, val run: suspend () -> String)

/** تعليمات كتابة تقرير من بيانات التطبيق. */
private const val REPORT_SYSTEM =
    "اكتب تقريراً منظماً بالعربية عن الموضوع المطلوب، معتمداً فقط على ما في تطبيق المستخدم (ملاحظاته ومحادثاته وملفاته ومشاريعه وذاكرته). " +
        "ابدأ بخلاصة من سطرين، ثم أقساماً بعناوين قصيرة: الوقائع والأرقام، والقرارات، والمهام والحالة، والأسئلة المفتوحة. " +
        "اذكر التواريخ والأرقام كما وردت، وميّز القديم من الحالي، ولا تخترع ما ليس في البيانات؛ وإن نقصت معلومة فاذكر أنها ناقصة."
