package app.notes.brain

import app.notes.data.Repo
import app.notes.data.path

/*
 * موصلات وحدات التطبيق الحالية. لإضافة وحدة جديدة (مشاريع، مهام…) يكفي موصل جديد يُسجَّل في السجل،
 * فيراها الذكاء ويبحث فيها دون تغيير أي شيء آخر.
 */

/** الملاحظات: مع قسمها، ومحادثتها، والملاحظات المرتبطة بها. */
class NotesConnector(private val repo: Repo) : DataConnector {
    override val name = "notes"
    override suspend fun load(): List<KItem> {
        val sections = repo.sections()
        val rel = repo.relations()
        val neighbours = HashMap<Long, MutableSet<String>>()
        rel.forEach { r ->
            neighbours.getOrPut(r.a) { mutableSetOf() } += "note:${r.b}"
            neighbours.getOrPut(r.b) { mutableSetOf() } += "note:${r.a}"
        }
        val history = repo.noteHistory()
        return repo.notes().map { n ->
            val sec = sections.firstOrNull { it.id == n.sectionId }
            // ما كانت عليه قبل التعديل (آخر نسختين)، ليعرف الذكاء الحالي من السابق
            val before = history[n.id].orEmpty().take(2).joinToString("") { (t, _) -> "\n(كانت سابقاً: «${t.take(300)}»)" }
            KItem(
                key = "note:${n.id}", type = KType.NOTE, title = sec?.path(sections).orEmpty(), text = n.text + before, time = n.time,
                links = buildSet {
                    if (n.convId != 0L) add("conv:${n.convId}")
                    add("sec:${n.sectionId}")
                    addAll(neighbours[n.id].orEmpty())
                },
            )
        }
    }
}

/** المحادثات: كل سؤال مع رده عنصر واحد، مرتبط بمحادثته. */
class ChatConnector(private val repo: Repo) : DataConnector {
    override val name = "chats"
    override suspend fun load(): List<KItem> {
        val out = mutableListOf<KItem>()
        for (c in repo.conversations()) {
            val msgs = repo.messages(c.id)
            var i = 0
            while (i < msgs.size) {
                val m = msgs[i]
                val reply = msgs.getOrNull(i + 1)?.takeIf { m.role == "user" && it.role == "assistant" }
                val text = if (m.role == "user") "هو: ${m.text}" + (reply?.let { "\nأنت: ${it.text}" } ?: "") else "أنت: ${m.text}"
                out += KItem("msg:${m.id}", KType.CHAT, c.title, text.take(4000), m.time, setOf("conv:${c.id}"))
                i += if (reply != null) 2 else 1
            }
        }
        return out
    }
}

/** الملفات المرفقة: محتواها المستخرج، مرتبطة بمحادثتها. */
class FilesConnector(private val repo: Repo) : DataConnector {
    override val name = "files"
    override suspend fun load(): List<KItem> = repo.files().map { f ->
        KItem("file:${f.id}", KType.FILE, f.name, f.content ?: "(لم يُستخرج محتواه بعد)", f.time, setOf("conv:${f.convId}"))
    }
}

/** ملخصات الكتب (الأقسام). */
class SummariesConnector(private val repo: Repo) : DataConnector {
    override val name = "summaries"
    override suspend fun load(): List<KItem> {
        val all = repo.sections()
        return all.filter { it.summary.isNotBlank() }.map { s ->
            KItem("sum:${s.id}", KType.SUMMARY, s.path(all), "${s.summary}\n(عدد ملاحظاته: ${s.count})", 0L, setOf("sec:${s.id}"))
        }
    }
}

/** الإعدادات الحالية (يعرف الذكاء حال التطبيق: من يرد، والحفظ، والكرة…). */
class PrefsConnector(private val describe: () -> String) : DataConnector {
    override val name = "prefs"
    override suspend fun load(): List<KItem> = listOf(KItem("prefs", KType.PREF, "حال التطبيق", describe(), System.currentTimeMillis()))
}

/** ذاكرة المحادثات: ملخص كل محادثة (مواضيع، قرارات، حلول، مهام)، مرتبط برسائلها. */
class EpisodesConnector(private val repo: Repo) : DataConnector {
    override val name = "episodes"
    override suspend fun load(): List<KItem> = repo.conversations().filter { it.summary.isNotBlank() }.map { c ->
        KItem("convsum:${c.id}", KType.EPISODE, c.title, c.summary, c.time, setOf("conv:${c.id}"))
    }
}

private fun statusLabel(s: String) = when (s) {
    "done" -> "منجزة"; "doing" -> "جارية"; "archived" -> "مؤرشف"; "active" -> "نشط"; else -> "لم تبدأ"
}

/** المشاريع: وصفها وحالتها ونسبة إنجازها ومهامها المفتوحة، ومرتبطة بما رُبط بها. */
class ProjectsConnector(private val repo: Repo, private val fmt: (Long) -> String) : DataConnector {
    override val name = "projects"
    override suspend fun load(): List<KItem> {
        val tasks = repo.tasks()
        val links = repo.projectLinks()
        return repo.projects().map { p ->
            val mine = tasks.filter { it.projectId == p.id }
            val done = mine.count { it.status == "done" }
            val open = mine.filter { it.status != "done" }
            val text = buildString {
                if (p.description.isNotBlank()) append(p.description).append('\n')
                append("الحالة: ${statusLabel(p.status)}. المهام: $done من ${mine.size} منجزة.")
                if (open.isNotEmpty()) append(" المفتوحة: ").append(open.joinToString("، ") { t ->
                    t.title + (if (t.due > 0) " (موعدها ${fmt(t.due)})" else "") + (if (t.status == "doing") " [جارية]" else "")
                })
            }
            KItem("project:${p.id}", KType.PROJECT, p.name, text, p.updated,
                links = (links[p.id].orEmpty() + mine.map { "task:${it.id}" }).toSet())
        }
    }
}

/** المهام: عنوانها وحالتها وموعدها ومشروعها. */
class TasksConnector(private val repo: Repo, private val fmt: (Long) -> String) : DataConnector {
    override val name = "tasks"
    override suspend fun load(): List<KItem> {
        val projects = repo.projects().associateBy { it.id }
        return repo.tasks().map { t ->
            val p = projects[t.projectId]
            val text = buildString {
                append(t.title).append(" — ").append(statusLabel(t.status))
                if (t.due > 0) append("، موعدها ${fmt(t.due)}")
                if (p != null) append("، ضمن مشروع «${p.name}»")
            }
            KItem("task:${t.id}", KType.TASK, p?.name ?: "مهمة مستقلة", text, t.updated,
                links = if (p != null) setOf("project:${p.id}") else emptySet())
        }
    }
}

/** الذاكرة طويلة المدى: الحالية والقديمة (موسومة بأنها قديمة وبما حلّ محلها). */
class MemoryConnector(private val repo: Repo) : DataConnector {
    override val name = "memory"
    override suspend fun load(): List<KItem> = MemoryLogic.items(repo.memories())
}

/** تنبيهات المراجعة الدورية (غير المغلقة): مكرر، تعارض، سؤال معلّق، مهمة متأخرة. */
class InsightsConnector(private val repo: Repo) : DataConnector {
    override val name = "insights"
    override suspend fun load(): List<KItem> = Consolidation.items(repo.insights())
}
