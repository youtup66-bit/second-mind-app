package app.notes.ai

import app.notes.data.Section
import app.notes.data.path
import org.json.JSONObject

/** أمر واحد فهمه الذكاء من طلب المستخدم (قبل التحقق والتأكيد). */
data class AppAction(val type: String, val args: Map<String, String>) {
    operator fun get(k: String): String = args[k].orEmpty().trim()
}

/** تحويل طلبات المستخدم بلغته إلى أوامر يفهمها التطبيق. */
object ActionPlanner {
    /** فحص سريع قبل سؤال الذكاء: هل يبدو الكلام أمراً للتطبيق؟ (يوفر وقت النموذج على الملاحظات العادية) */
    private val verbs = Regex(
        "(^|\\s)(انشي|انشئ|اصنع|اضف|زد|احذف|امسح|ازل|الغ|انقل|حول|غير|بدل|سم|اعد تسميه|لخص|افتح|اعرض|" +
            "شغل|اوقف|فعل|عطل|اجعل|كبر|صغر|خذ نسخه|انسخ|استخدم|انجزت|اكملت|اربط|ابدا|ارشف|اكتب|سجل|دون|عدل|صحح|حدث)",
    )
    private val nouns = Regex("(قسم|اقسام|كتاب|ملاحظ|كره|نسخه احتياطيه|النموذج|gemini|claude|جيميني|الذكاء|لون|فرعي|مشروع|مشاريع|مهمه|مهام|تقرير|محادثه)", RegexOption.IGNORE_CASE)

    fun looksLikeCommand(text: String): Boolean {
        val t = Arabic.normalize(text)
        // «تذكّر أن…» و«انسَ…» أوامر للذاكرة ولو بلا اسم قسم أو مشروع
        if (text.length < 400 && Regex("(^|\\s)(تذكر|انس|احفظ في ذاكرتك)(\\s|$)").containsMatchIn(t)) return true
        return text.length < 400 && verbs.containsMatchIn(t) && nouns.containsMatchIn(t)
    }

    fun prompt(sections: List<Section>, extra: String = ""): String = buildString {
        append("أنت منفّذ أوامر لتطبيق ملاحظات اسمه Note AI. حوّل طلب المستخدم إلى أوامر JSON فقط، بلا أي نص آخر.\n")
        append("إن لم يكن الكلام طلباً لتغيير التطبيق (ملاحظة أو سؤال أو فضفضة) فأعد بالضبط: {\"actions\":[]}\n")
        append("استخدم أسماء الأقسام كما هي في القائمة.\n\nالأقسام الحالية:\n")
        sections.forEach { append("- ").append(it.path(sections)).append('\n') }
        if (extra.isNotBlank()) append('\n').append(extra).append('\n')
        append(
            """
الأوامر المتاحة:
{"type":"create_section","name":"اسم القسم","parent":"القسم الأب أو فارغ"}
{"type":"rename_section","section":"القسم","new_name":"الاسم الجديد"}
{"type":"delete_section","section":"القسم","move_to":"قسم تنتقل إليه ملاحظاته أو فارغ"}
{"type":"move_section","section":"القسم","parent":"القسم الأب الجديد، أو فارغ ليصبح رئيسياً"}
{"type":"move_notes","query":"كلمة موجودة في نص الملاحظات","from":"قسم أو فارغ","to":"القسم الهدف"}
{"type":"delete_notes","query":"كلمة موجودة في نص الملاحظات","section":"قسم أو فارغ"}
{"type":"summarize_section","section":"القسم"}
{"type":"open_book","section":"القسم"}
{"type":"backup_now"}
{"type":"bubble","on":"true أو false أو فارغ","color":"بنفسجي|أزرق|فيروزي|أخضر|برتقالي|أحمر|وردي|أبيض|رمادي أو فارغ","size":"صغير|متوسط|كبير أو فارغ"}
{"type":"switch_ai","target":"gemini أو claude أو basic أو اسم نموذج على الهاتف"}
{"type":"create_note","text":"نص الملاحظة","section":"القسم أو فارغ ليصنّفها الذكاء"}
{"type":"edit_note","query":"كلمات تحدد الملاحظة","new_text":"النص الجديد كاملاً"}
{"type":"link_notes","a":"كلمات من الملاحظة الأولى","b":"كلمات من الثانية","why":"سبب الربط"}
{"type":"link_all"}
{"type":"report","topic":"موضوع التقرير"}
{"type":"rename_conversation","title":"العنوان الجديد للمحادثة الحالية"}
{"type":"remember","kind":"fact أو decision أو preference أو instruction","subject":"موضوع قصير","text":"ما يُتذكر"}
{"type":"forget","query":"كلمات من الذكرى التي تُنسى"}
{"type":"create_project","name":"اسم المشروع","description":"وصف قصير أو فارغ"}
{"type":"add_task","title":"عنوان المهمة","project":"اسم المشروع أو فارغ لمهمة مستقلة","due":"YYYY-MM-DD أو فارغ"}
{"type":"set_task_status","task":"كلمات من عنوان المهمة","status":"todo أو doing أو done"}
{"type":"set_project_status","project":"اسم المشروع","status":"active أو done أو archived"}
{"type":"link_to_project","project":"اسم المشروع","what":"conversation (هذه المحادثة) أو notes (ملاحظات فيها كلمة)","query":"الكلمة إن كانت notes"}

أمثلة:
"أنشئ قسم جيم تحت رياضة" ← {"actions":[{"type":"create_section","name":"جيم","parent":"رياضة"}]}
"احذف قسم أحلام" ← {"actions":[{"type":"delete_section","section":"أحلام","move_to":""}]}
"انقل ملاحظات القهوة إلى صحة" ← {"actions":[{"type":"move_notes","query":"القهوة","from":"","to":"صحة"}]}
"اجعل الكرة خضراء وصغيرة" ← {"actions":[{"type":"bubble","on":"","color":"أخضر","size":"صغير"}]}
"أنشئ مشروع تجديد البيت وأضف له مهمة شراء الدهان يوم 2026-12-10" ← {"actions":[{"type":"create_project","name":"تجديد البيت","description":""},{"type":"add_task","title":"شراء الدهان","project":"تجديد البيت","due":"2026-12-10"}]}
"أنجزت مهمة الدهان" ← {"actions":[{"type":"set_task_status","task":"الدهان","status":"done"}]}
"اربط هذه المحادثة بمشروع المستشفى" ← {"actions":[{"type":"link_to_project","project":"المستشفى","what":"conversation","query":""}]}
"اكتب ملاحظة: موعد الصيانة يوم السبت" ← {"actions":[{"type":"create_note","text":"موعد الصيانة يوم السبت","section":""}]}
"عدّل ملاحظة الكاميرات: صارت ٨ كاميرات في الأرضي" ← {"actions":[{"type":"edit_note","query":"الكاميرات","new_text":"٨ كاميرات في الطابق الأرضي"}]}
"اكتب تقريراً عن نظام الكاميرات" ← {"actions":[{"type":"report","topic":"نظام الكاميرات"}]}
"تذكّر أني أفضّل الردود القصيرة" ← {"actions":[{"type":"remember","kind":"preference","subject":"أسلوب الرد","text":"يفضّل الردود القصيرة"}]}
"انسَ موضوع السفر إلى تركيا" ← {"actions":[{"type":"forget","query":"السفر إلى تركيا"}]}
"اشتريت قهوة اليوم" ← {"actions":[]}
            """.trimIndent(),
        )
    }

    /** يقرأ JSON من رد النموذج (يتسامح مع نص زائد حوله). */
    fun parse(raw: String): List<AppAction> {
        val start = raw.indexOf('{')
        val end = raw.lastIndexOf('}')
        if (start < 0 || end <= start) return emptyList()
        return runCatching {
            val arr = JSONObject(raw.substring(start, end + 1)).optJSONArray("actions") ?: return emptyList()
            (0 until arr.length()).mapNotNull { i ->
                val o = arr.optJSONObject(i) ?: return@mapNotNull null
                val type = o.optString("type").trim()
                if (type.isEmpty()) return@mapNotNull null
                val args = HashMap<String, String>()
                o.keys().forEach { k -> if (k != "type") args[k] = o.optString(k) }
                AppAction(type, args)
            }
        }.getOrDefault(emptyList())
    }
}
