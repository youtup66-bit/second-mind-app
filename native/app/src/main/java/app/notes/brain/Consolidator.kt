package app.notes.brain

import android.content.Context
import androidx.work.Constraints
import androidx.work.CoroutineWorker
import androidx.work.ExistingPeriodicWorkPolicy
import androidx.work.NetworkType
import androidx.work.PeriodicWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import app.notes.ai.AiEngine
import app.notes.ai.ClaudeEngine
import app.notes.ai.GeminiEngine
import app.notes.ai.ModelManager
import app.notes.data.Db
import app.notes.data.Repo
import org.json.JSONObject
import java.util.concurrent.TimeUnit

/** نتيجة مراجعة واحدة (للعرض). */
data class ConsolidationReport(
    val chatsSummarized: Int, val memoriesAdded: Int, val booksUpdated: Int, val insightsAdded: Int,
)

/**
 * المراجعة الدورية للعقل: تلخيص المحادثات، واستخراج الذاكرة من الجديد، وتحديث ملخصات الكتب،
 * وكشف المكرر والمتعارض والمعلّق والمتأخر. لا تحذف شيئاً؛ تنتج تنبيهات للمراجعة.
 */
class Consolidator(private val repo: Repo, private val engine: AiEngine) {

    suspend fun run(): ConsolidationReport {
        val now = System.currentTimeMillis()
        val last = repo.meta("last_consolidation")?.toLongOrNull() ?: 0L
        var chats = 0; var mems = 0; var books = 0

        // ١) تلخيص المحادثات التي زادت رسائلها منذ آخر تلخيص
        for (c in repo.conversations().take(30)) {
            val msgs = repo.messages(c.id)
            if (msgs.size < 2 || msgs.size - c.summaryCount < 2) continue
            val transcript = msgs.joinToString("\n") { (if (it.role == "user") "هو: " else "أنت: ") + it.text.take(3000) }
            val s = runCatching { engine.summarizeChat(c.title, transcript) }.getOrNull() ?: continue
            repo.setConvSummary(c.id, s, msgs.size); chats++
        }

        // ٢) الذاكرة من المحادثات الجديدة منذ آخر مراجعة
        val fresh = repo.messagesSince(last).groupBy { it.convId }.entries.take(10)
        for ((cid, msgs) in fresh) {
            val dialog = msgs.takeLast(20).joinToString("\n") { (if (it.role == "user") "هو: " else "أنت: ") + it.text.take(1500) }
            val all = repo.memories()
            val raw = runCatching { engine.extractMemories(MemoryLogic.SYSTEM, MemoryLogic.user(dialog, all.filter { it.current }.takeLast(40))) }.getOrNull() ?: continue
            val plan = MemoryLogic.plan(all, MemoryLogic.parse(raw))
            val ids = plan.add.map { c -> repo.addMemory(c.kind.id, c.subject, c.text, "conv:$cid") }
            plan.outdate.forEach { (oldId, idx) -> repo.outdateMemory(oldId, ids[idx]) }
            mems += ids.size
        }

        // ٣) ملخصات الكتب التي زادت ملاحظاتها ٥ فأكثر
        for (s in repo.sections()) {
            if (s.count == 0 || (s.summary.isNotBlank() && s.count - s.summaryCount < 5)) continue
            if (s.summary.isBlank() && s.count < 5) continue
            val notes = repo.notes(s.id)
            val text = runCatching { engine.summarize(s, notes) }.getOrNull() ?: continue
            repo.setSummary(s.id, text, notes.size); books++
        }

        // ٤) التنبيهات: مكرر، تعارض، سؤال معلّق، مهمة متأخرة
        val candidates = mutableListOf<NewInsight>()
        val notes = repo.notes()
        val byId = notes.associateBy { it.id }
        Consolidation.duplicates(notes.takeLast(400).map { it.id to it.text }).take(20).forEach { (a, b) ->
            candidates += NewInsight(InsightKind.DUPLICATE, "ملاحظتان متشابهتان: «${byId[a]?.text?.take(50)}» و«${byId[b]?.text?.take(50)}»", "note:$a,note:$b")
        }
        for (g in Consolidation.conflictGroups(repo.memories()).take(10)) {
            val list = g.joinToString("\n") { "${it.id}. ${it.text}" }
            val raw = runCatching {
                engine.complete(
                    "هل بين هذه الذكريات عن موضوع واحد تعارض حقيقي (لا يمكن أن تكون صحيحة معاً)؟ أعد JSON فقط: {\"conflict\":true|false,\"why\":\"سبب قصير\"}",
                    "الموضوع: ${g.first().subject}\n$list",
                )
            }.getOrNull() ?: continue
            val obj = runCatching { JSONObject(raw.substring(raw.indexOf('{'), raw.lastIndexOf('}') + 1)) }.getOrNull() ?: continue
            if (obj.optBoolean("conflict")) candidates += NewInsight(
                InsightKind.CONFLICT,
                "تعارض في «${g.first().subject}»: " + g.joinToString(" / ") { "«${it.text}»" } + obj.optString("why").takeIf { it.isNotBlank() }?.let { " — $it" }.orEmpty(),
                g.joinToString(",") { "mem:${it.id}" },
            )
        }
        Consolidation.openQuestions(repo.conversations().filter { it.summary.isNotBlank() }.map { it.id to it.summary }).take(30).forEach { (cid, q) ->
            candidates += NewInsight(InsightKind.QUESTION, q, "conv:$cid#${q.hashCode()}")
        }
        Consolidation.overdue(repo.tasks().map { Triple(it.id, it.title, it.status to it.due) }, now).forEach { (id, title, _) ->
            candidates += NewInsight(InsightKind.OVERDUE, "فات موعد مهمة «$title»", "task:$id")
        }
        val added = Consolidation.fresh(repo.insights(), candidates)
        added.forEach { repo.addInsight(it.kind.id, it.text, it.ref) }

        repo.setMeta("last_consolidation", now.toString())
        return ConsolidationReport(chats, mems, books, added.size)
    }

    companion object {
        private const val WORK = "brain-consolidation"

        /** المراجعة كل ١٢ ساعة عند توفر الإنترنت. */
        fun schedule(ctx: Context) {
            WorkManager.getInstance(ctx).enqueueUniquePeriodicWork(
                WORK, ExistingPeriodicWorkPolicy.KEEP,
                PeriodicWorkRequestBuilder<ConsolidationWorker>(12, TimeUnit.HOURS)
                    .setConstraints(Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build())
                    .build(),
            )
        }

        /** الذكاء على الإنترنت المختار (Gemini أو Claude)، أو null. */
        fun onlineEngine(ctx: Context): AiEngine? {
            val mm = ModelManager(ctx)
            return when (mm.activePath) {
                "gemini" -> mm.geminiKey.takeIf { it.isNotBlank() }?.let { GeminiEngine(it, mm.geminiModel) }
                "claude" -> mm.claudeKey.takeIf { it.isNotBlank() }?.let { runCatching { ClaudeEngine(it, mm.claudeModel) }.getOrNull() }
                else -> null
            }
        }
    }
}

/** يعمل في الخلفية ولو كان التطبيق مغلقاً؛ يتوقف بهدوء إن لم يكن Gemini أو Claude مختاراً. */
class ConsolidationWorker(ctx: Context, params: WorkerParameters) : CoroutineWorker(ctx, params) {
    override suspend fun doWork(): Result {
        val engine = Consolidator.onlineEngine(applicationContext) ?: return Result.success()
        return try {
            Consolidator(Repo(Db.get(applicationContext)), engine).run(); Result.success()
        } catch (e: Throwable) {
            if (runAttemptCount < 2) Result.retry() else Result.failure()
        }
    }
}
