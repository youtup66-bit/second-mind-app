package app.notes.data

import android.content.ContentValues
import android.content.Context
import android.database.sqlite.SQLiteDatabase
import android.database.sqlite.SQLiteOpenHelper

data class Section(
    val id: Long, val name: String, val icon: String, val keywords: String, val count: Int = 0,
    /** آخر ملخص للكتاب، وعدد صفحاته وقت التلخيص. */
    val summary: String = "", val summaryCount: Int = 0,
    /** القسم الأب (0 = قسم رئيسي). */
    val parentId: Long = 0,
)

/** الاسم الكامل مع الآباء، مثل: رياضة ← جيم. */
fun Section.path(all: List<Section>): String {
    val names = mutableListOf(name)
    var p = parentId
    var guard = 0
    while (p != 0L && guard++ < 10) {
        val parent = all.firstOrNull { it.id == p } ?: break
        names.add(0, parent.name); p = parent.parentId
    }
    return names.joinToString(" ← ")
}
data class Note(val id: Long, val text: String, val sectionId: Long, val convId: Long, val time: Long)
data class Msg(val id: Long, val convId: Long, val role: String, val text: String, val time: Long)
/** ملف أرفقه المستخدم، ومحتواه المستخرج (null إن لم يُستخرج بعد). */
data class FileRow(
    val id: Long, val msgId: Long, val convId: Long, val name: String, val mime: String,
    val path: String, val content: String?, val time: Long,
)

data class Project(
    val id: Long, val name: String, val description: String, val status: String, val created: Long, val updated: Long,
)

data class Task(
    val id: Long, val projectId: Long, val title: String, val status: String, val due: Long, val created: Long, val updated: Long,
)

data class Conversation(
    val id: Long, val title: String, val time: Long,
    /** ملخص المحادثة (مواضيع، قرارات، حلول، مهام، أسئلة معلّقة) وعدد رسائلها وقت التلخيص. */
    val summary: String = "", val summaryCount: Int = 0,
)

/** كل البيانات محفوظة على الهاتف فقط في قاعدة SQLite. */
class Db(ctx: Context) : SQLiteOpenHelper(ctx, "notes.db", null, 11) {

    override fun onCreate(db: SQLiteDatabase) {
        db.execSQL("CREATE TABLE sections(id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT, icon TEXT, keywords TEXT, summary TEXT DEFAULT '', summary_count INTEGER DEFAULT 0, parent_id INTEGER DEFAULT 0)")
        db.execSQL("CREATE TABLE notes(id INTEGER PRIMARY KEY AUTOINCREMENT, text TEXT, section_id INTEGER, conv_id INTEGER, time INTEGER)")
        db.execSQL("CREATE TABLE conversations(id INTEGER PRIMARY KEY AUTOINCREMENT, title TEXT, time INTEGER, summary TEXT DEFAULT '', summary_count INTEGER DEFAULT 0)")
        db.execSQL(EMBED_TABLE)
        db.execSQL(RELATIONS_TABLE); db.execSQL(LINKED_TABLE)
        db.execSQL(FILES_TABLE)
        db.execSQL(PROJECTS_TABLE); db.execSQL(TASKS_TABLE); db.execSQL(PROJECT_LINKS_TABLE)
        db.execSQL(MEMORIES_TABLE)
        db.execSQL(INSIGHTS_TABLE); db.execSQL(META_TABLE)
        db.execSQL(NOTE_HISTORY_TABLE)
        db.execSQL("CREATE TABLE messages(id INTEGER PRIMARY KEY AUTOINCREMENT, conv_id INTEGER, role TEXT, text TEXT, time INTEGER)")
        DEFAULT_SECTIONS.forEach { (name, icon, kw) ->
            db.insert("sections", null, ContentValues().apply {
                put("name", name); put("icon", icon); put("keywords", kw)
            })
        }
    }

    override fun onUpgrade(db: SQLiteDatabase, oldVersion: Int, newVersion: Int) {
        if (oldVersion < 2) {
            db.execSQL("ALTER TABLE sections ADD COLUMN summary TEXT DEFAULT ''")
            db.execSQL("ALTER TABLE sections ADD COLUMN summary_count INTEGER DEFAULT 0")
        }
        if (oldVersion < 3) db.execSQL(EMBED_TABLE)
        if (oldVersion < 4) db.execSQL("ALTER TABLE sections ADD COLUMN parent_id INTEGER DEFAULT 0")
        if (oldVersion < 5) { db.execSQL(RELATIONS_TABLE); db.execSQL(LINKED_TABLE) }
        if (oldVersion < 6) db.execSQL(FILES_TABLE)
        if (oldVersion < 9) db.execSQL(MEMORIES_TABLE)
        if (oldVersion < 10) { db.execSQL(INSIGHTS_TABLE); db.execSQL(META_TABLE) }
        if (oldVersion < 11) db.execSQL(NOTE_HISTORY_TABLE)
        if (oldVersion < 8) { db.execSQL(PROJECTS_TABLE); db.execSQL(TASKS_TABLE); db.execSQL(PROJECT_LINKS_TABLE) }
        if (oldVersion < 7) {
            db.execSQL("ALTER TABLE conversations ADD COLUMN summary TEXT DEFAULT ''")
            db.execSQL("ALTER TABLE conversations ADD COLUMN summary_count INTEGER DEFAULT 0")
        }
    }

    companion object {
        @Volatile private var instance: Db? = null

        /** نسخة واحدة لكل التطبيق (الواجهة والنسخ الاحتياطي في الخلفية). */
        fun get(ctx: Context): Db = instance ?: synchronized(this) {
            instance ?: Db(ctx.applicationContext).also { instance = it }
        }

        /** بصمة المعنى لكل ملاحظة (متجه أرقام). */
        /** علاقات أكدها الذكاء بين الملاحظات، مع سببها (a < b دائماً). */
        /** الملفات المرفقة: تُحفظ على الهاتف، ومعها محتواها المستخرج (نص، جداول، وصف الصور). */
        /** النسخ السابقة لكل ملاحظة عُدّلت (لا يضيع ما كان). */
        /** بداية سبب الروابط التي طلبها المستخدم (لا تُحذف عند تعديل الملاحظة). */
        const val USER_LINK = "بطلبك"
        const val NOTE_HISTORY_TABLE = "CREATE TABLE note_history(id INTEGER PRIMARY KEY AUTOINCREMENT, note_id INTEGER, text TEXT, time INTEGER)"
        /** تنبيهات المراجعة الدورية: مكرر، تعارض، سؤال معلّق، مهمة متأخرة. */
        const val INSIGHTS_TABLE = "CREATE TABLE insights(id INTEGER PRIMARY KEY AUTOINCREMENT, kind TEXT, text TEXT, ref TEXT, created INTEGER, dismissed INTEGER DEFAULT 0)"
        /** قيم داخلية (مثل وقت آخر مراجعة). */
        const val META_TABLE = "CREATE TABLE meta(key TEXT PRIMARY KEY, value TEXT)"
        /** الذاكرة طويلة المدى: نوع، موضوع، نص، حالة (current/outdated)، مصدر، وما حلّ محلها. */
        const val MEMORIES_TABLE = "CREATE TABLE memories(id INTEGER PRIMARY KEY AUTOINCREMENT, kind TEXT, subject TEXT, text TEXT, status TEXT DEFAULT 'current', source TEXT, created INTEGER, replaced_by INTEGER DEFAULT 0)"
        /** المشاريع: اسم ووصف وحالة (active، done، archived). */
        const val PROJECTS_TABLE = "CREATE TABLE projects(id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT, description TEXT, status TEXT DEFAULT 'active', created INTEGER, updated INTEGER)"
        /** المهام: داخل مشروع (project_id) أو مستقلة (0)، بحالة (todo، doing، done) وموعد اختياري. */
        const val TASKS_TABLE = "CREATE TABLE tasks(id INTEGER PRIMARY KEY AUTOINCREMENT, project_id INTEGER DEFAULT 0, title TEXT, status TEXT DEFAULT 'todo', due INTEGER DEFAULT 0, created INTEGER, updated INTEGER)"
        /** ما رُبط بالمشروع: "note:5"، "conv:3"، "file:2". */
        const val PROJECT_LINKS_TABLE = "CREATE TABLE project_links(project_id INTEGER, item_key TEXT, PRIMARY KEY(project_id, item_key))"
        const val FILES_TABLE = "CREATE TABLE files(id INTEGER PRIMARY KEY AUTOINCREMENT, msg_id INTEGER, conv_id INTEGER, name TEXT, mime TEXT, path TEXT, content TEXT, time INTEGER)"
        const val RELATIONS_TABLE = "CREATE TABLE relations(a INTEGER, b INTEGER, why TEXT, time INTEGER, PRIMARY KEY(a, b))"
        /** ملاحظات فحصها الذكاء بحثاً عن روابط. */
        const val LINKED_TABLE = "CREATE TABLE linked(note_id INTEGER PRIMARY KEY)"
        const val EMBED_TABLE = "CREATE TABLE embeddings(note_id INTEGER PRIMARY KEY, vec BLOB)"

        /** الأقسام الافتراضية: الاسم، الأيقونة، كلمات دالة (للتصنيف المبدئي قبل الذكاء الصناعي). */
        val DEFAULT_SECTIONS = listOf(
            Triple("مهام", "✅", "لازم يجب اعمل افعل انجز موعد اشتري ارسل اتصل غدا بكره مهمه واجب"),
            Triple("أفكار", "💡", "فكره خطر تطبيق مشروع ابتكار لو نعمل اقتراح تصميم ابداع"),
            Triple("قلق", "😟", "قلق خايف خوف متوتر توتر مشكله ضغط حزين زعلان تعبان"),
            Triple("تفكير", "🤔", "افكر اتساءل ربما يمكن احس اشعر معنى لماذا"),
            Triple("ذكريات", "📷", "تذكرت ذكرى زمان كنت طفولتي امس يوم سافرت"),
            Triple("امتنان", "🙏", "شكرا الحمد ممتن سعيد فرحان جميل نعمه"),
            Triple("أحلام", "🌙", "حلمت حلم نمت منام الليله"),
            Triple("قرارات", "⚖️", "قررت قرار ساختار اخترت سابدا ساتوقف"),
            Triple("أسئلة", "❓", "كيف متى اين هل ماذا من سؤال"),
        )
    }
}

class Repo(private val helper: Db) {
    private val db get() = helper.writableDatabase

    fun sections(): List<Section> {
        val out = mutableListOf<Section>()
        db.rawQuery(
            "SELECT s.id, s.name, s.icon, s.keywords, (SELECT COUNT(*) FROM notes n WHERE n.section_id = s.id), s.summary, s.summary_count, s.parent_id FROM sections s ORDER BY s.id",
            null
        ).use { c -> while (c.moveToNext()) out += Section(c.getLong(0), c.getString(1), c.getString(2), c.getString(3), c.getInt(4), c.getString(5) ?: "", c.getInt(6), c.getLong(7)) }
        return out
    }

    fun addSection(name: String, icon: String, parentId: Long = 0): Long = db.insert("sections", null, ContentValues().apply {
        put("name", name); put("icon", icon); put("keywords", ""); put("parent_id", parentId)
    })

    fun renameSection(id: Long, name: String) {
        db.update("sections", ContentValues().apply { put("name", name) }, "id = ?", arrayOf(id.toString()))
    }

    fun setParent(id: Long, parentId: Long) {
        db.update("sections", ContentValues().apply { put("parent_id", parentId) }, "id = ?", arrayOf(id.toString()))
    }

    /** حذف قسم: تنتقل ملاحظاته إلى [moveTo]، وأقسامه الفرعية إلى أبيه. لا تُحذف أي ملاحظة. */
    fun deleteSection(id: Long, moveTo: Long, parentOfDeleted: Long) {
        db.beginTransaction()
        try {
            db.update("notes", ContentValues().apply { put("section_id", moveTo) }, "section_id = ?", arrayOf(id.toString()))
            db.update("sections", ContentValues().apply { put("parent_id", parentOfDeleted) }, "parent_id = ?", arrayOf(id.toString()))
            db.delete("sections", "id = ?", arrayOf(id.toString()))
            db.setTransactionSuccessful()
        } finally { db.endTransaction() }
    }

    fun moveNotes(ids: List<Long>, to: Long) = ids.forEach { moveNote(it, to) }

    fun deleteNotes(ids: List<Long>) = ids.forEach { deleteNote(it) }

    fun setSummary(sectionId: Long, summary: String, count: Int) {
        db.update("sections", ContentValues().apply { put("summary", summary); put("summary_count", count) }, "id = ?", arrayOf(sectionId.toString()))
    }

    fun addNote(text: String, sectionId: Long, convId: Long): Long = db.insert("notes", null, ContentValues().apply {
        put("text", text); put("section_id", sectionId); put("conv_id", convId); put("time", System.currentTimeMillis())
    })

    fun moveNote(noteId: Long, sectionId: Long) {
        db.update("notes", ContentValues().apply { put("section_id", sectionId) }, "id = ?", arrayOf(noteId.toString()))
    }

    fun deleteNote(noteId: Long) {
        db.delete("notes", "id = ?", arrayOf(noteId.toString()))
        db.delete("embeddings", "note_id = ?", arrayOf(noteId.toString()))
        clearRelations(noteId)
    }

    /** تعديل نص ملاحظة (وقسمها اختيارياً)؛ تُحذف بصمة المعنى القديمة لتُحسب من جديد. */
    // ---- روابط الذكاء ----
    fun addRelation(r: app.notes.ai.Relation) {
        val (a, b) = if (r.a < r.b) r.a to r.b else r.b to r.a
        db.insertWithOnConflict("relations", null, ContentValues().apply {
            put("a", a); put("b", b); put("why", r.why); put("time", System.currentTimeMillis())
        }, SQLiteDatabase.CONFLICT_REPLACE)
    }

    fun relations(): List<app.notes.ai.Relation> {
        val out = mutableListOf<app.notes.ai.Relation>()
        db.rawQuery("SELECT a, b, why FROM relations", null).use { c ->
            while (c.moveToNext()) out += app.notes.ai.Relation(c.getLong(0), c.getLong(1), c.getString(2) ?: "")
        }
        return out
    }

    /** حذف روابط الملاحظة ليعيد الذكاء ربطها؛ [keepUser] يُبقي الروابط التي طلبها المستخدم. */
    fun clearRelations(noteId: Long, keepUser: Boolean = false) {
        db.delete(
            "relations", if (keepUser) "(a = ? OR b = ?) AND why NOT LIKE '${Db.USER_LINK}%'" else "a = ? OR b = ?",
            arrayOf(noteId.toString(), noteId.toString()),
        )
        db.delete("linked", "note_id = ?", arrayOf(noteId.toString()))
    }

    /** النسخ السابقة للملاحظات: معرّف الملاحظة ← (النص، وقت التعديل)، الأحدث أولاً. */
    fun noteHistory(): Map<Long, List<Pair<String, Long>>> {
        val out = HashMap<Long, MutableList<Pair<String, Long>>>()
        db.rawQuery("SELECT note_id, text, time FROM note_history ORDER BY id DESC", null).use { c ->
            while (c.moveToNext()) out.getOrPut(c.getLong(0)) { mutableListOf() } += (c.getString(1) ?: "") to c.getLong(2)
        }
        return out
    }

    fun markLinked(noteId: Long) {
        db.insertWithOnConflict("linked", null, ContentValues().apply { put("note_id", noteId) }, SQLiteDatabase.CONFLICT_IGNORE)
    }

    /** ملاحظات لم يفحصها الذكاء بعد (الأحدث أولاً). */
    fun unlinkedNotes(): List<Note> {
        val out = mutableListOf<Note>()
        db.rawQuery(
            "SELECT id, text, section_id, conv_id, time FROM notes WHERE id NOT IN (SELECT note_id FROM linked) ORDER BY time DESC",
            null,
        ).use { c -> while (c.moveToNext()) out += Note(c.getLong(0), c.getString(1), c.getLong(2), c.getLong(3), c.getLong(4)) }
        return out
    }

    fun updateNote(noteId: Long, text: String, sectionId: Long? = null) {
        // حفظ النسخة السابقة قبل التعديل
        db.rawQuery("SELECT text FROM notes WHERE id = ?", arrayOf(noteId.toString())).use { c ->
            if (c.moveToFirst() && c.getString(0) != text) db.insert("note_history", null, ContentValues().apply {
                put("note_id", noteId); put("text", c.getString(0)); put("time", System.currentTimeMillis())
            })
        }
        clearRelations(noteId, keepUser = true)
        db.update("notes", ContentValues().apply {
            put("text", text); if (sectionId != null) put("section_id", sectionId)
        }, "id = ?", arrayOf(noteId.toString()))
        db.delete("embeddings", "note_id = ?", arrayOf(noteId.toString()))
    }

    /** الملاحظة المحفوظة من رسالة في محادثة. */
    fun findNote(convId: Long, text: String): Long? =
        db.rawQuery("SELECT id FROM notes WHERE conv_id = ? AND text = ? ORDER BY id DESC LIMIT 1", arrayOf(convId.toString(), text))
            .use { c -> if (c.moveToFirst()) c.getLong(0) else null }

    fun updateMessage(id: Long, text: String) {
        db.update("messages", ContentValues().apply { put("text", text) }, "id = ?", arrayOf(id.toString()))
    }

    fun deleteMessage(id: Long) { db.delete("messages", "id = ?", arrayOf(id.toString())) }

    fun saveVector(noteId: Long, v: FloatArray) {
        val buf = java.nio.ByteBuffer.allocate(v.size * 4).order(java.nio.ByteOrder.LITTLE_ENDIAN)
        v.forEach { buf.putFloat(it) }
        db.insertWithOnConflict("embeddings", null, ContentValues().apply {
            put("note_id", noteId); put("vec", buf.array())
        }, SQLiteDatabase.CONFLICT_REPLACE)
    }

    fun vectors(): Map<Long, FloatArray> {
        val out = HashMap<Long, FloatArray>()
        db.rawQuery("SELECT note_id, vec FROM embeddings", null).use { c ->
            while (c.moveToNext()) {
                val b = java.nio.ByteBuffer.wrap(c.getBlob(1)).order(java.nio.ByteOrder.LITTLE_ENDIAN).asFloatBuffer()
                out[c.getLong(0)] = FloatArray(b.remaining()).also { b.get(it) }
            }
        }
        return out
    }

    /** ملاحظات بلا بصمة معنى بعد (لفهرستها). */
    fun notesWithoutVector(): List<Note> {
        val out = mutableListOf<Note>()
        db.rawQuery(
            "SELECT id, text, section_id, conv_id, time FROM notes WHERE id NOT IN (SELECT note_id FROM embeddings) ORDER BY time DESC",
            null,
        ).use { c -> while (c.moveToNext()) out += Note(c.getLong(0), c.getString(1), c.getLong(2), c.getLong(3), c.getLong(4)) }
        return out
    }

    fun clearVectors() { db.delete("embeddings", null, null) }

    fun notes(sectionId: Long? = null): List<Note> {
        val out = mutableListOf<Note>()
        val (where, args) = if (sectionId == null) "" to null else "WHERE section_id = ?" to arrayOf(sectionId.toString())
        db.rawQuery("SELECT id, text, section_id, conv_id, time FROM notes $where ORDER BY time", args).use { c ->
            while (c.moveToNext()) out += Note(c.getLong(0), c.getString(1), c.getLong(2), c.getLong(3), c.getLong(4))
        }
        return out
    }

    fun newConversation(title: String): Long = db.insert("conversations", null, ContentValues().apply {
        put("title", title); put("time", System.currentTimeMillis())
    })

    fun renameConversation(id: Long, title: String) {
        db.update("conversations", ContentValues().apply { put("title", title) }, "id = ?", arrayOf(id.toString()))
    }

    fun setConvSummary(id: Long, summary: String, count: Int) {
        db.update("conversations", ContentValues().apply { put("summary", summary); put("summary_count", count) }, "id = ?", arrayOf(id.toString()))
    }

    fun conversations(): List<Conversation> {
        val out = mutableListOf<Conversation>()
        db.rawQuery("SELECT id, title, time, summary, summary_count FROM conversations ORDER BY time DESC", null).use { c ->
            while (c.moveToNext()) out += Conversation(c.getLong(0), c.getString(1), c.getLong(2), c.getString(3) ?: "", c.getInt(4))
        }
        return out
    }

    fun addMessage(convId: Long, role: String, text: String): Msg {
        val time = System.currentTimeMillis()
        val id = db.insert("messages", null, ContentValues().apply {
            put("conv_id", convId); put("role", role); put("text", text); put("time", time)
        })
        db.update("conversations", ContentValues().apply { put("time", time) }, "id = ?", arrayOf(convId.toString()))
        return Msg(id, convId, role, text, time)
    }

    // ---- المراجعة الدورية ----
    fun addInsight(kind: String, text: String, ref: String): Long = db.insert("insights", null, ContentValues().apply {
        put("kind", kind); put("text", text); put("ref", ref); put("created", System.currentTimeMillis())
    })

    fun dismissInsight(id: Long) {
        db.update("insights", ContentValues().apply { put("dismissed", 1) }, "id = ?", arrayOf(id.toString()))
    }

    fun insights(): List<app.notes.brain.Insight> {
        val out = mutableListOf<app.notes.brain.Insight>()
        db.rawQuery("SELECT id, kind, text, ref, created, dismissed FROM insights ORDER BY id DESC", null).use { c ->
            while (c.moveToNext()) out += app.notes.brain.Insight(
                c.getLong(0), app.notes.brain.InsightKind.of(c.getString(1) ?: ""), c.getString(2) ?: "", c.getString(3) ?: "",
                c.getLong(4), c.getInt(5) == 1,
            )
        }
        return out
    }

    fun meta(key: String): String? =
        db.rawQuery("SELECT value FROM meta WHERE key = ?", arrayOf(key)).use { c -> if (c.moveToFirst()) c.getString(0) else null }

    fun setMeta(key: String, value: String) {
        db.insertWithOnConflict("meta", null, ContentValues().apply { put("key", key); put("value", value) }, SQLiteDatabase.CONFLICT_REPLACE)
    }

    /** رسائل أُضيفت بعد وقت معيّن (الأقدم أولاً). */
    fun messagesSince(time: Long): List<Msg> {
        val out = mutableListOf<Msg>()
        db.rawQuery("SELECT id, conv_id, role, text, time FROM messages WHERE time > ? ORDER BY id", arrayOf(time.toString())).use { c ->
            while (c.moveToNext()) out += Msg(c.getLong(0), c.getLong(1), c.getString(2), c.getString(3), c.getLong(4))
        }
        return out
    }

    // ---- الذاكرة طويلة المدى ----
    fun addMemory(kind: String, subject: String, text: String, source: String): Long = db.insert("memories", null, ContentValues().apply {
        put("kind", kind); put("subject", subject); put("text", text); put("status", "current"); put("source", source)
        put("created", System.currentTimeMillis())
    })

    /** تعليم ذكرى بأنها قديمة (لا تُحذف)، مع ما حلّ محلها. */
    fun outdateMemory(id: Long, replacedBy: Long) {
        db.update("memories", ContentValues().apply { put("status", "outdated"); put("replaced_by", replacedBy) }, "id = ?", arrayOf(id.toString()))
    }

    fun deleteMemory(id: Long) { db.delete("memories", "id = ?", arrayOf(id.toString())) }

    fun memories(): List<app.notes.brain.Memory> {
        val out = mutableListOf<app.notes.brain.Memory>()
        db.rawQuery("SELECT id, kind, subject, text, status, source, created, replaced_by FROM memories ORDER BY id", null).use { c ->
            while (c.moveToNext()) out += app.notes.brain.Memory(
                c.getLong(0), app.notes.brain.MemKind.of(c.getString(1) ?: ""), c.getString(2) ?: "", c.getString(3) ?: "",
                c.getString(4) ?: "current", c.getString(5) ?: "", c.getLong(6), c.getLong(7),
            )
        }
        return out
    }

    // ---- المشاريع والمهام ----
    fun addProject(name: String, description: String): Long {
        val t = System.currentTimeMillis()
        return db.insert("projects", null, ContentValues().apply {
            put("name", name); put("description", description); put("status", "active"); put("created", t); put("updated", t)
        })
    }

    fun updateProject(id: Long, name: String? = null, description: String? = null, status: String? = null) {
        db.update("projects", ContentValues().apply {
            name?.let { put("name", it) }; description?.let { put("description", it) }; status?.let { put("status", it) }
            put("updated", System.currentTimeMillis())
        }, "id = ?", arrayOf(id.toString()))
    }

    fun projects(): List<Project> {
        val out = mutableListOf<Project>()
        db.rawQuery("SELECT id, name, description, status, created, updated FROM projects ORDER BY updated DESC", null).use { c ->
            while (c.moveToNext()) out += Project(c.getLong(0), c.getString(1) ?: "", c.getString(2) ?: "", c.getString(3) ?: "active", c.getLong(4), c.getLong(5))
        }
        return out
    }

    fun addTask(title: String, projectId: Long, due: Long): Long {
        val t = System.currentTimeMillis()
        val id = db.insert("tasks", null, ContentValues().apply {
            put("title", title); put("project_id", projectId); put("status", "todo"); put("due", due); put("created", t); put("updated", t)
        })
        if (projectId != 0L) updateProject(projectId)
        return id
    }

    fun setTaskStatus(id: Long, status: String) {
        db.update("tasks", ContentValues().apply { put("status", status); put("updated", System.currentTimeMillis()) }, "id = ?", arrayOf(id.toString()))
    }

    fun deleteTask(id: Long) { db.delete("tasks", "id = ?", arrayOf(id.toString())) }

    fun tasks(): List<Task> {
        val out = mutableListOf<Task>()
        db.rawQuery("SELECT id, project_id, title, status, due, created, updated FROM tasks ORDER BY created", null).use { c ->
            while (c.moveToNext()) out += Task(c.getLong(0), c.getLong(1), c.getString(2) ?: "", c.getString(3) ?: "todo", c.getLong(4), c.getLong(5), c.getLong(6))
        }
        return out
    }

    fun linkToProject(projectId: Long, itemKey: String) {
        db.insertWithOnConflict("project_links", null, ContentValues().apply { put("project_id", projectId); put("item_key", itemKey) }, SQLiteDatabase.CONFLICT_IGNORE)
        updateProject(projectId)
    }

    fun unlinkFromProject(projectId: Long, itemKey: String) {
        db.delete("project_links", "project_id = ? AND item_key = ?", arrayOf(projectId.toString(), itemKey))
    }

    fun projectLinks(): Map<Long, List<String>> {
        val out = HashMap<Long, MutableList<String>>()
        db.rawQuery("SELECT project_id, item_key FROM project_links", null).use { c ->
            while (c.moveToNext()) out.getOrPut(c.getLong(0)) { mutableListOf() } += c.getString(1)
        }
        return out
    }

    // ---- الملفات المرفقة ----
    fun addFile(msgId: Long, convId: Long, name: String, mime: String, path: String, content: String?): Long =
        db.insert("files", null, ContentValues().apply {
            put("msg_id", msgId); put("conv_id", convId); put("name", name); put("mime", mime)
            put("path", path); put("content", content); put("time", System.currentTimeMillis())
        })

    fun setFileContent(id: Long, content: String) {
        db.update("files", ContentValues().apply { put("content", content) }, "id = ?", arrayOf(id.toString()))
    }

    fun files(): List<FileRow> {
        val out = mutableListOf<FileRow>()
        db.rawQuery("SELECT id, msg_id, conv_id, name, mime, path, content, time FROM files ORDER BY id", null).use { c ->
            while (c.moveToNext()) out += FileRow(
                c.getLong(0), c.getLong(1), c.getLong(2), c.getString(3) ?: "", c.getString(4) ?: "",
                c.getString(5) ?: "", if (c.isNull(6)) null else c.getString(6), c.getLong(7),
            )
        }
        return out
    }

    /** رسائل المحادثات الأخرى (الأحدث أولاً)، ليتذكر الذكاء ما دار سابقاً. */
    fun messagesOutside(convId: Long, limit: Int): List<Msg> {
        val out = mutableListOf<Msg>()
        db.rawQuery(
            "SELECT id, conv_id, role, text, time FROM messages WHERE conv_id != ? ORDER BY id DESC LIMIT ?",
            arrayOf(convId.toString(), limit.toString()),
        ).use { c -> while (c.moveToNext()) out += Msg(c.getLong(0), c.getLong(1), c.getString(2), c.getString(3), c.getLong(4)) }
        return out
    }

    fun messages(convId: Long): List<Msg> {
        val out = mutableListOf<Msg>()
        db.rawQuery("SELECT id, conv_id, role, text, time FROM messages WHERE conv_id = ? ORDER BY id", arrayOf(convId.toString())).use { c ->
            while (c.moveToNext()) out += Msg(c.getLong(0), c.getLong(1), c.getString(2), c.getString(3), c.getLong(4))
        }
        return out
    }
}
