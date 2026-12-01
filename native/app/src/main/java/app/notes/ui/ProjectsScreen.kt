package app.notes.ui

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextDecoration
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import app.notes.data.Pdf
import app.notes.data.Project
import app.notes.data.ReportBlock
import app.notes.data.Task
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

private val dueFmt = SimpleDateFormat("d MMM", Locale("ar"))

private fun statusAr(s: String) = when (s) { "done" -> "منتهٍ"; "archived" -> "مؤرشف"; else -> "نشط" }

/** المشاريع والمهام: قائمة المشاريع بنسبة إنجازها، والمهام المستقلة، وتفاصيل كل مشروع. */
@Composable
fun ProjectsScreen(state: AppState) {
    var openId by remember { mutableStateOf<Long?>(null) }
    var adding by remember { mutableStateOf(false) }
    val open = state.projects.firstOrNull { it.id == openId }

    if (open != null) {
        BackHandler { openId = null }
        ProjectDetail(state, open, onBack = { openId = null })
        return
    }

    LazyColumn(
        Modifier.fillMaxSize().background(Bg),
        contentPadding = PaddingValues(16.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        item {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Column(Modifier.weight(1f)) {
                    Text("المشاريع", color = TextMain, fontSize = 22.sp, fontWeight = FontWeight.Bold)
                    Text("أو اطلب من الذكاء: «أنشئ مشروع…»، «أضف مهمة…»، «أنجزت…»", color = TextDim, fontSize = 12.sp)
                }
                Box(
                    Modifier.clip(CircleShape).background(Panel2).clickable { adding = true }
                        .padding(horizontal = 14.dp, vertical = 8.dp),
                ) { Text("＋ مشروع", color = TextMain) }
            }
        }
        val visible = state.projects.filter { it.status != "archived" } + state.projects.filter { it.status == "archived" }
        if (visible.isEmpty()) item { Text("لا مشاريع بعد.", color = TextDim) }
        items(visible, key = { it.id }) { p -> ProjectCard(state, p) { openId = p.id } }

        val loose = state.tasks.filter { it.projectId == 0L }
        if (loose.isNotEmpty()) {
            item { Text("مهام مستقلة", color = TextDim, fontSize = 13.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(top = 8.dp)) }
            items(loose, key = { "t${it.id}" }) { t -> TaskRow(state, t) }
        }
        item { AddTaskRow { state.addTask(it, 0L) } }
    }

    if (adding) {
        var name by remember { mutableStateOf("") }
        var desc by remember { mutableStateOf("") }
        AlertDialog(
            onDismissRequest = { adding = false },
            containerColor = Panel,
            title = { Text("مشروع جديد", color = TextMain) },
            text = {
                Column {
                    OutlinedTextField(name, { name = it }, label = { Text("الاسم") }, singleLine = true)
                    Spacer(Modifier.height(8.dp))
                    OutlinedTextField(desc, { desc = it }, label = { Text("الوصف (اختياري)") })
                }
            },
            confirmButton = { TextButton(enabled = name.isNotBlank(), onClick = { state.addProject(name, desc); adding = false }) { Text("إنشاء") } },
            dismissButton = { TextButton(onClick = { adding = false }) { Text("إلغاء") } },
        )
    }
}

@Composable
private fun ProjectCard(state: AppState, p: Project, onOpen: () -> Unit) {
    val mine = state.tasks.filter { it.projectId == p.id }
    val done = mine.count { it.status == "done" }
    Column(
        Modifier.fillMaxWidth().clip(RoundedCornerShape(18.dp)).background(Panel).clickable(onClick = onOpen).padding(14.dp),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(p.name, color = if (p.status == "archived") TextDim else TextMain, fontWeight = FontWeight.Bold, modifier = Modifier.weight(1f))
            Text(statusAr(p.status), color = if (p.status == "active") Accent2 else TextDim, fontSize = 12.sp)
        }
        if (p.description.isNotBlank()) Text(p.description, color = TextDim, fontSize = 13.sp, maxLines = 2)
        Spacer(Modifier.height(8.dp))
        LinearProgressIndicator(progress = { if (mine.isEmpty()) 0f else done / mine.size.toFloat() }, modifier = Modifier.fillMaxWidth())
        Text(
            "$done من ${mine.size} مهمة منجزة · ${state.projectLinks[p.id].orEmpty().size} عنصر مربوط",
            color = TextDim, fontSize = 12.sp, modifier = Modifier.padding(top = 4.dp),
        )
    }
}

@Composable
private fun TaskRow(state: AppState, t: Task) {
    val done = t.status == "done"
    Row(
        Modifier.fillMaxWidth().clip(RoundedCornerShape(12.dp)).background(Panel).padding(horizontal = 10.dp, vertical = 6.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        // الضغط على الدائرة ينجز المهمة أو يعيدها
        Box(
            Modifier.size(26.dp).clip(CircleShape).background(if (done) Accent else Panel2).clickable { state.toggleTask(t) },
            contentAlignment = Alignment.Center,
        ) { if (done) Text("✓", color = Color.White, fontSize = 14.sp) }
        Spacer(Modifier.width(10.dp))
        Column(Modifier.weight(1f)) {
            Text(
                t.title, color = if (done) TextDim else TextMain, fontSize = 15.sp,
                textDecoration = if (done) TextDecoration.LineThrough else null,
            )
            val extra = listOfNotNull(
                t.due.takeIf { it > 0 }?.let { "موعدها ${dueFmt.format(Date(it))}" + if (!done && it < System.currentTimeMillis()) " ⚠️ متأخرة" else "" },
                if (t.status == "doing") "جارية" else null,
            )
            if (extra.isNotEmpty()) Text(extra.joinToString(" · "), color = TextDim, fontSize = 12.sp)
        }
        Text("✕", color = TextDim, fontSize = 14.sp, modifier = Modifier.clip(CircleShape).clickable { state.deleteTask(t.id) }.padding(8.dp))
    }
}

@Composable
private fun AddTaskRow(onAdd: (String) -> Unit) {
    var text by remember { mutableStateOf("") }
    Row(verticalAlignment = Alignment.CenterVertically) {
        OutlinedTextField(text, { text = it }, singleLine = true, modifier = Modifier.weight(1f), placeholder = { Text("مهمة جديدة…", color = TextDim) })
        TextButton(enabled = text.isNotBlank(), onClick = { onAdd(text); text = "" }) { Text("إضافة") }
    }
}

@Composable
private fun ProjectDetail(state: AppState, p: Project, onBack: () -> Unit) {
    val mine = state.tasks.filter { it.projectId == p.id }
    val links = state.projectLinks[p.id].orEmpty()
    val savePdf = rememberPdfSaver()
    LazyColumn(
        Modifier.fillMaxSize().background(Bg),
        contentPadding = PaddingValues(16.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        item {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.size(40.dp).clip(CircleShape).clickable(onClick = onBack), contentAlignment = Alignment.Center) {
                    Text("→", color = TextMain, fontSize = 22.sp)
                }
                Text(p.name, color = TextMain, fontSize = 20.sp, fontWeight = FontWeight.Bold, modifier = Modifier.weight(1f))
                // تقرير المشروع: وصفه ومهامه وما رُبط به
                PdfChip {
                    savePdf(Report(
                        fileName = "مشروع ${safeFileName(p.name)}.pdf",
                        title = "مشروع: ${p.name}",
                        subtitle = "${Pdf.now()} · ${mine.count { it.status == "done" }} من ${mine.size} مهمة منجزة",
                        blocks = listOfNotNull(
                            p.description.takeIf { it.isNotBlank() }?.let { ReportBlock("الوصف", it) },
                            ReportBlock("المهام", mine.joinToString("\n") { (if (it.status == "done") "✓ " else "○ ") + it.title }.ifEmpty { "لا مهام" }),
                            links.takeIf { it.isNotEmpty() }?.let { ReportBlock("المرتبط بالمشروع", it.joinToString("\n") { k -> state.describeLink(k) }) },
                        ),
                    ))
                }
            }
            if (p.description.isNotBlank()) Text(p.description, color = TextDim, fontSize = 14.sp, modifier = Modifier.padding(vertical = 6.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                listOf("active", "done", "archived").forEach { s ->
                    val on = p.status == s
                    Text(
                        statusAr(s), color = if (on) Color.White else TextDim, fontSize = 13.sp,
                        modifier = Modifier.clip(RoundedCornerShape(12.dp)).background(if (on) Accent else Panel2)
                            .clickable { state.setProjectStatus(p.id, s) }.padding(horizontal = 12.dp, vertical = 6.dp),
                    )
                }
            }
            Text("المهام", color = TextDim, fontSize = 13.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(top = 12.dp))
        }
        items(mine.sortedBy { it.status == "done" }, key = { it.id }) { t -> TaskRow(state, t) }
        item { AddTaskRow { state.addTask(it, p.id) } }
        item {
            Text("مرتبط بالمشروع", color = TextDim, fontSize = 13.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(top = 12.dp))
            if (links.isEmpty()) Text("لا شيء بعد. في المحادثة قل: «اربط هذه المحادثة بمشروع ${p.name}».", color = TextDim, fontSize = 12.sp)
        }
        items(links, key = { it }) { k ->
            Row(
                Modifier.fillMaxWidth().clip(RoundedCornerShape(12.dp)).background(Panel).padding(horizontal = 10.dp, vertical = 8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(state.describeLink(k), color = TextMain, fontSize = 14.sp, maxLines = 2, modifier = Modifier.weight(1f))
                Text("✕", color = TextDim, modifier = Modifier.clip(CircleShape).clickable { state.unlinkFromProject(p.id, k) }.padding(6.dp))
            }
        }
    }
}
