package app.notes.brain

import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** اختبارات العقل الشامل: البحث الهجين، والزمن، والروابط، وبناء السياق، وتسجيل الوحدات الجديدة. */
class BrainTest {
    private val day = 86_400_000L
    private val now = 1_800_000_000_000L
    private val fmt: (Long) -> String = { "t$it" }

    private fun note(id: Int, text: String, ageDays: Double = 3.0, links: Set<String> = emptySet()) =
        KItem("note:$id", KType.NOTE, "عام", text, now - (ageDays * day).toLong(), links)

    private fun chat(id: Int, text: String, ageDays: Double, conv: Int = id) =
        KItem("msg:$id", KType.CHAT, "محادثة $conv", text, now - (ageDays * day).toLong(), setOf("conv:$conv"))

    /** سيناريو ١: ملاحظة محفوظة، ثم سؤال عنها بكلمات مختلفة الصيغة في محادثة جديدة. */
    @Test fun findsNoteFromNewConversation() {
        val items = listOf(
            note(1, "اشتريت ٦ كاميرات للطابق الأرضي من نوع 2.8"),
            note(2, "موعد طبيب الأسنان يوم الأحد"),
            note(3, "فكرة تطبيق لتنظيم المكتبة"),
        )
        val r = Retriever(items).search("كم كاميرا في الطابق الارضي؟", now)
        assertEquals("note:1", r.first().item.key)
    }

    /** الصيغ العربية: «الكاميرات» و«كاميرا» و«للطابق» تتطابق. */
    @Test fun arabicStemsMatch() {
        assertEquals(Tokens.of("الكاميرات"), Tokens.of("كاميرا"))
        assertEquals(Tokens.of("للطابق"), Tokens.of("الطابق"))
    }

    /** سيناريو ٣: «ماذا ناقشنا أمس؟» يجد محادثة الأمس لا غيرها. */
    @Test fun yesterdayConversation() {
        val items = listOf(
            chat(1, "هو: لنضع خطة لتسويق المشروع\nأنت: نبدأ بقائمة العملاء", ageDays = 1.0),
            chat(2, "هو: أريد خطة للسفر\nأنت: حدد الميزانية أولاً", ageDays = 6.0),
        )
        val r = Retriever(items).search("ماذا ناقشنا أمس؟", now)
        assertEquals("msg:1", r.first().item.key)
        assertFalse(r.any { it.item.key == "msg:2" && it.score >= r.first().score })
    }

    /** سيناريو ٤: سؤال يحتاج ملاحظات ومحادثات معاً. */
    @Test fun combinesNotesAndConversations() {
        val items = listOf(
            note(1, "نظام الكاميرات: ٦ في الأرضي و٤ في الأول"),
            chat(2, "هو: أي جهاز تسجيل يناسب نظام الكاميرات؟\nأنت: جهاز NVR بـ ١٦ قناة", ageDays = 10.0),
            note(3, "وصفة الكعك"),
        )
        val types = Retriever(items).search("ما تفاصيل نظام الكاميرات؟", now).map { it.item.type }.toSet()
        assertTrue(KType.NOTE in types && KType.CHAT in types)
    }

    /** سيناريو ٥: تتبّع الروابط يجلب ما يتصل بالنتيجة ولو لم يشاركها الكلمات. */
    @Test fun followsRelationships() {
        val items = listOf(
            note(1, "مشروع المستشفى: التسليم في مارس", links = setOf("note:2")),
            note(2, "طلب عرض سعر من المورد", links = setOf("note:1")),
            note(3, "قائمة التسوق"),
        )
        val keys = Retriever(items).search("مشروع المستشفى", now).map { it.item.key }
        assertTrue("note:2" in keys)
        assertFalse("note:3" in keys)
    }

    /** سيناريو ٧: المعلومة الأحدث تتقدم عند التساوي. */
    @Test fun latestVersionFirst() {
        val items = listOf(
            note(1, "سعر الكاميرا ٢٠٠ دولار", ageDays = 40.0),
            note(2, "سعر الكاميرا ٢٥٠ دولار", ageDays = 1.0),
        )
        assertEquals("note:2", Retriever(items).search("سعر الكاميرا", now).first().item.key)
    }

    /** بصمات المعنى: كلمات مختلفة ومعنى قريب. */
    @Test fun semanticMatch() {
        val items = listOf(note(1, "سيارتي تعطلت في الطريق"), note(2, "موعد الاجتماع"))
        val vec = mapOf("note:1" to floatArrayOf(1f, 0f), "note:2" to floatArrayOf(0f, 1f))
        val r = Retriever(items) { vec[it.key] }.search("مشاكل المركبة", now, queryVector = floatArrayOf(0.9f, 0.1f))
        assertEquals("note:1", r.first().item.key)
    }

    /** عقل صغير: يُعطى كله للذكاء. */
    @Test fun smallBrainGivesEverything() {
        val items = listOf(note(1, "أولى"), chat(2, "هو: ثانية", 1.0), KItem("file:1", KType.FILE, "a.pdf", "محتوى الملف", now))
        val c = ContextBuilder.build(items, emptyList(), budget = 10_000, fmt)
        assertTrue(c.all)
        listOf("أولى", "ثانية", "محتوى الملف").forEach { assertTrue(c.stable.contains(it)) }
    }

    /** عقل كبير: لا يُحمَّل كله، بل الأكثر صلة ضمن الحد. */
    @Test fun largeBrainUsesRetrievalWithinBudget() {
        val items = (1..800).map { note(it, "ملاحظة عادية رقم $it " + "نص ".repeat(40), ageDays = it.toDouble()) } +
            note(9999, "رمز البوابة السري هو ٤٤٧١", ageDays = 300.0)
        val results = Retriever(items).search("ما رمز البوابة؟", now)
        val c = ContextBuilder.build(items, results, budget = 5_000, fmt)
        assertFalse(c.all)
        assertTrue(c.volatile.contains("٤٤٧١"))
        assertTrue(c.volatile.length <= 5_000 + 500)
    }

    /** سيناريو ١٠: وحدة جديدة تُسجَّل فيبحث فيها الذكاء، وموصل يفشل لا يوقف الباقي. */
    @Test fun newModuleIsSearchable() = runBlocking {
        val reg = BrainRegistry()
        reg.register(object : DataConnector {
            override val name = "notes"
            override suspend fun load() = listOf(note(1, "ملاحظة عن الحديقة"))
        })
        reg.register(object : DataConnector {
            override val name = "projects"
            override suspend fun load() = listOf(KItem("project:1", KType.OTHER, "مشروع البيت", "تجديد المطبخ قبل الصيف", now))
        })
        reg.register(object : DataConnector {
            override val name = "broken"
            override suspend fun load(): List<KItem> = error("فشل")
        })
        val items = reg.loadAll()
        assertEquals(2, items.size)
        assertEquals("project:1", Retriever(items).search("متى تجديد المطبخ؟", now).first().item.key)
    }

    // ===== المرحلة ٢: ذاكرة المحادثات =====

    /** «ما الحل الذي اقترحته للطابعة؟» يجد ملخص تلك المحادثة، ثم رسائلها عبر الرابط. */
    @Test fun episodeSummaryLeadsToConversation() {
        val items = listOf(
            KItem("convsum:5", KType.EPISODE, "مشكلة الطابعة", "- الحلول والاقتراحات: إعادة تثبيت التعريف وتغيير الكابل", now - 4 * day, setOf("conv:5")),
            chat(1, "هو: الجهاز لا يطبع شيئاً\nأنت: جرّب إعادة تثبيت التعريف", ageDays = 4.0, conv = 5),
            chat(2, "هو: ما أفضل وقت للرياضة؟\nأنت: الصباح", ageDays = 2.0, conv = 6),
        )
        val r = Retriever(items).search("ما الحل الذي اقترحته للطابعة؟", now)
        assertEquals("convsum:5", r.first().item.key)
        assertTrue(r.any { it.item.key == "msg:1" })
        assertFalse(r.any { it.item.key == "msg:2" })
    }

    /** «واصل خطتنا السابقة» يجد ملخص المحادثة التي فيها الخطة. */
    @Test fun continuePreviousPlan() {
        val items = listOf(
            KItem("convsum:1", KType.EPISODE, "خطة التسويق", "- القرارات: نبدأ بحملة على إنستغرام\n- المهام المتفق عليها: تصميم ٣ منشورات", now - 10 * day, setOf("conv:1")),
            KItem("convsum:2", KType.EPISODE, "وصفة كيك", "- المواضيع: مقادير الكيك", now - day, setOf("conv:2")),
        )
        assertEquals("convsum:1", Retriever(items).search("لنكمل خطة التسويق السابقة", now).first().item.key)
    }

    /** الأزمنة: «قبل يومين» و«قبل أسبوع». */
    @Test fun moreTimePhrases() {
        val two = TimeFilter.parse("ماذا قلنا قبل يومين؟", now)!!
        assertTrue(now - 2 * day in two)
        assertFalse(now - 4 * day in two)
        val week = TimeFilter.parse("ماذا ناقشنا قبل أسبوع؟", now)!!
        assertTrue(now - 7 * day in week)
        assertFalse(now - day in week)
    }

    /** ملخصات المحادثات تظهر في السياق المعطى للذكاء. */
    @Test fun episodesAppearInContext() {
        val items = listOf(KItem("convsum:1", KType.EPISODE, "خطة التسويق", "- القرارات: حملة إنستغرام", now))
        val c = ContextBuilder.build(items, emptyList(), budget = 10_000, fmt)
        assertTrue(c.stable.contains("ملخص محادثة") && c.stable.contains("حملة إنستغرام"))
    }

    // ===== المرحلة ٣: المشاريع والمهام =====

    private fun project(id: Int, name: String, text: String, links: Set<String>) = KItem("project:$id", KType.PROJECT, name, text, now - day, links)
    private fun task(id: Int, text: String, project: Int) = KItem("task:$id", KType.TASK, "", text, now - day, setOf("project:$project"))

    /** السؤال عن مشروع يجلب مهامه وملاحظاته المربوطة به. */
    @Test fun projectBringsItsTasksAndNotes() {
        val items = listOf(
            project(1, "تجديد البيت", "الحالة: نشط", setOf("note:1", "task:1")),
            task(1, "شراء الدهان — لم تبدأ، ضمن مشروع «تجديد البيت»", 1),
            note(1, "لون الصالة رمادي فاتح"),
            note(2, "وصفة الكعك"),
        )
        val keys = Retriever(items).search("ما وضع مشروع تجديد البيت؟", now).map { it.item.key }
        assertEquals("project:1", keys.first())
        assertTrue("task:1" in keys && "note:1" in keys)
        assertFalse("note:2" in keys)
    }

    /** السؤال عن ملاحظة يجلب المشروع الذي رُبطت به (الاتجاه المعاكس). */
    @Test fun noteBringsItsProject() {
        val items = listOf(
            project(1, "تجديد البيت", "الحالة: نشط", setOf("note:1")),
            note(1, "لون الصالة رمادي فاتح"),
        )
        val keys = Retriever(items).search("ما لون الصالة؟", now).map { it.item.key }
        assertEquals("note:1", keys.first())
        assertTrue("project:1" in keys)
    }

    /** «ما المهام المتبقية؟» يجد المهام غير المنجزة. */
    @Test fun findsOpenTasks() {
        val items = listOf(
            task(1, "شراء الدهان — لم تبدأ", 1),
            task(2, "تركيب الإضاءة — منجزة", 1),
            note(1, "فكرة رواية"),
        )
        val keys = Retriever(items).search("ما المهام التي لم تبدأ؟", now).map { it.item.key }
        assertEquals("task:1", keys.first())
    }

    // ===== المرحلة ٤: الذاكرة الموحدة =====

    private fun mem(id: Long, kind: MemKind, text: String, status: String = "current", by: Long = 0, ageDays: Double = 5.0) =
        Memory(id, kind, "", text, status, "conv:1", now - (ageDays * day).toLong(), by)

    /** قراءة ما يقترحه الذكاء، وتجاهل الفارغ والنوع المجهول (يصير حقيقة). */
    @Test fun parsesMemoryCandidates() {
        val raw = "نص زائد {\"memories\":[{\"kind\":\"decision\",\"subject\":\"الكاميرات\",\"text\":\"اعتماد كاميرات 2.8 للأرضي\",\"replaces\":0}," +
            "{\"kind\":\"weird\",\"subject\":\"\",\"text\":\"يعمل مهندساً\"},{\"kind\":\"fact\",\"text\":\"\"}]}"
        val c = MemoryLogic.parse(raw)
        assertEquals(2, c.size)
        assertEquals(MemKind.DECISION, c[0].kind)
        assertEquals(MemKind.FACT, c[1].kind)
    }

    /** لا تكرار، والتغيير لا يمحو القديم بل يعلّمه قديماً ويشير إلى الجديد. */
    @Test fun replacingKeepsHistory() {
        val existing = listOf(mem(1, MemKind.DECISION, "الميزانية ٥٠٠٠ دولار"), mem(2, MemKind.FACT, "يسكن في بغداد"))
        val plan = MemoryLogic.plan(existing, listOf(
            MemCandidate(MemKind.DECISION, "الميزانية", "الميزانية ٧٠٠٠ دولار", replaces = 1),
            MemCandidate(MemKind.FACT, "", "يسكن في بغداد", replaces = 0),   // مكررة
            MemCandidate(MemKind.FACT, "", "يحب القهوة", replaces = 99),      // يستبدل شيئاً غير موجود
        ))
        assertEquals(2, plan.add.size)
        assertEquals(listOf(1L to 0), plan.outdate)
        assertEquals(0L, plan.add[1].replaces)
    }

    /** سيناريو ٨: القرار القديم يبقى معروفاً بأنه قديم، والحالي يتقدم. */
    @Test fun currentDecisionBeatsOutdated() {
        val mems = listOf(
            mem(1, MemKind.DECISION, "الميزانية ٥٠٠٠ دولار", status = "outdated", by = 2, ageDays = 30.0),
            mem(2, MemKind.DECISION, "الميزانية ٧٠٠٠ دولار", ageDays = 2.0),
        )
        val items = MemoryLogic.items(mems)
        assertTrue(items.first { it.key == "mem:1" }.text.contains("قديم") && items.first { it.key == "mem:1" }.text.contains("٧٠٠٠"))
        assertEquals("mem:2", Retriever(items).search("كم الميزانية؟", now).first().item.key)
    }

    /** التعليمات والتفضيلات الحالية فقط تصل مع كل رسالة. */
    @Test fun standingInstructions() {
        val s = MemoryLogic.standing(listOf(
            mem(1, MemKind.PREFERENCE, "يفضّل الردود القصيرة"),
            mem(2, MemKind.INSTRUCTION, "اكتب التواريخ بالهجري", status = "outdated"),
            mem(3, MemKind.FACT, "يعمل مهندساً"),
        ))
        assertTrue(s.contains("الردود القصيرة"))
        assertFalse(s.contains("الهجري") || s.contains("مهندس"))
    }

    // ===== المرحلة ٥: التوحيد الدوري =====

    /** كشف المكرر: النص نفسه أو تشابه كبير، لا الملاحظات المختلفة. */
    @Test fun findsDuplicateNotes() {
        val d = Consolidation.duplicates(listOf(
            1L to "اشتريت ٦ كاميرات للطابق الأرضي من نوع 2.8",
            2L to "اشتريت ٦ كاميرات للطابق الأرضي نوع 2.8",
            3L to "موعد طبيب الأسنان يوم الأحد",
            4L to "موعد طبيب الأسنان يوم الأحد",
            5L to "فكرة رواية عن البحر",
        ))
        assertTrue(1L to 2L in d)
        assertTrue(3L to 4L in d)
        assertFalse(d.any { it.first == 5L || it.second == 5L })
    }

    /** مرشحو التعارض: موضوع واحد ونوع واحد ونصوص مختلفة، والقديم لا يدخل. */
    @Test fun conflictCandidates() {
        val g = Consolidation.conflictGroups(listOf(
            Memory(1, MemKind.FACT, "عدد الكاميرات", "٦ كاميرات في الأرضي", "current", "", now),
            Memory(2, MemKind.FACT, "عدد الكاميرات", "٨ كاميرات في الأرضي", "current", "", now),
            Memory(3, MemKind.FACT, "عدد الكاميرات", "٤ كاميرات", "outdated", "", now),
            Memory(4, MemKind.PREFERENCE, "القهوة", "يحب القهوة", "current", "", now),
        ))
        assertEquals(1, g.size)
        assertEquals(setOf(1L, 2L), g.first().map { it.id }.toSet())
    }

    /** الأسئلة المعلّقة من ملخصات المحادثات (تحت عنوانها فقط). */
    @Test fun openQuestionsFromSummaries() {
        val s = "المواضيع:\n- نظام الكاميرات\nأسئلة معلّقة:\n- هل يكفي جهاز تسجيل ٨ قنوات؟\n- متى يصل المورد؟\nالقرارات:\n- اعتماد نوع 2.8"
        val q = Consolidation.openQuestions(listOf(7L to s)).map { it.second }
        assertEquals(listOf("هل يكفي جهاز تسجيل ٨ قنوات؟", "متى يصل المورد؟"), q)
    }

    /** المهام المتأخرة: غير منجزة وفات موعدها فقط. */
    @Test fun overdueTasks() {
        val o = Consolidation.overdue(listOf(
            Triple(1L, "شراء الدهان", "todo" to now - day),
            Triple(2L, "تركيب الإضاءة", "done" to now - day),
            Triple(3L, "دفع الفاتورة", "todo" to now + day),
            Triple(4L, "بلا موعد", "todo" to 0L),
        ), now)
        assertEquals(listOf(1L), o.map { it.first })
    }

    /** التنبيه نفسه لا يتكرر ولو أُغلق سابقاً. */
    @Test fun insightsNotRepeated() {
        val existing = listOf(Insight(1, InsightKind.OVERDUE, "فات موعد مهمة «شراء الدهان»", "task:1", now, dismissed = true))
        val f = Consolidation.fresh(existing, listOf(
            NewInsight(InsightKind.OVERDUE, "فات موعد مهمة «شراء الدهان»", "task:1"),
            NewInsight(InsightKind.OVERDUE, "فات موعد مهمة «الفاتورة»", "task:3"),
            NewInsight(InsightKind.OVERDUE, "فات موعد مهمة «الفاتورة»", "task:3"),
        ))
        assertEquals(listOf("task:3"), f.map { it.ref })
    }

    // ===== المرحلة ٦: أوامر أوسع =====

    /** الطلبات الجديدة تُعرف أوامرَ، والكلام العادي لا. */
    @Test fun recognizesNewCommands() {
        listOf(
            "اكتب ملاحظة: موعد الصيانة يوم السبت",
            "عدّل ملاحظة الكاميرات: صارت ٨",
            "اكتب تقريراً عن نظام الكاميرات",
            "اربط ملاحظة الكاميرات بملاحظة المورد",
            "سمِّ هذه المحادثة خطة الكاميرات",
            "أنجزت مهمة الدهان",
            "تذكّر أني أفضّل الردود القصيرة",
        ).forEach { assertTrue(it, app.notes.ai.ActionPlanner.looksLikeCommand(it)) }
        listOf("اشتريت قهوة اليوم", "أشعر بالتعب").forEach { assertFalse(it, app.notes.ai.ActionPlanner.looksLikeCommand(it)) }
    }

    /** قراءة الأوامر الجديدة من رد الذكاء. */
    @Test fun parsesNewActions() {
        val raw = "{\"actions\":[{\"type\":\"edit_note\",\"query\":\"الكاميرات\",\"new_text\":\"٨ كاميرات\"}," +
            "{\"type\":\"report\",\"topic\":\"نظام الكاميرات\"},{\"type\":\"link_notes\",\"a\":\"كاميرات\",\"b\":\"المورد\",\"why\":\"نفس الطلب\"}]}"
        val a = app.notes.ai.ActionPlanner.parse(raw)
        assertEquals(listOf("edit_note", "report", "link_notes"), a.map { it.type })
        assertEquals("٨ كاميرات", a[0]["new_text"])
        assertEquals("نفس الطلب", a[2]["why"])
    }

    /** الملاحظة المعدّلة: الذكاء يرى الحالي ويعرف السابق، والبحث يجدها بالحالي. */
    @Test fun editedNoteKeepsPreviousVersion() {
        val items = listOf(note(1, "٨ كاميرات في الطابق الأرضي\n(كانت سابقاً: «٦ كاميرات في الطابق الأرضي»)"), note(2, "وصفة الكعك"))
        val top = Retriever(items).search("كم كاميرا في الطابق الأرضي؟", now).first().item
        assertEquals("note:1", top.key)
        assertTrue(top.text.startsWith("٨") && top.text.contains("كانت سابقاً"))
    }
}
