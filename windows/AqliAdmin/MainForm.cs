using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace AqliAdmin
{
    public sealed class MainForm : Form
    {
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();
        private HttpClient _http;
        private Form _networkSettingsDialog;
        private FlowLayoutPanel _launcherIcons;
        private ComboBox _networkAdapter;
        private Label _networkDetails;
        private TextBox _serverAddress;
        private TextBox _serverMacAddress;
        private TextBox _serverDnsName;
        private TextBox _httpPort;
        private TextBox _httpsPort;
        private TextBox _serverUrl;
        private TextBox _password;
        private Label _loginStatus;
        private Label _serverSummary;
        private Label _structureStatus;
        private Label _accountStatus;
        private Label _backupStatus;
        private Label _updateStatus;
        private TreeView _structureTree;
        private DataGridView _usersGrid;
        private TextBox _accountUsername;
        private TextBox _accountName;
        private TextBox _accountNode;
        private ComboBox _accountRole;
        private TextBox _updateConfirmation;
        private ComboBox _updateBranch;
        private TextBox _backupList;
        private Dictionary<string, object> _structure;
        private long _expectedStructureVersion;
        private bool _selectedAdapterUsesDhcp;
        private string _selectedAdapterId;

        private sealed class ServerSetupDialog : Form
        {
            private readonly TextBox _pfxPassword;
            private readonly TextBox _pfxPasswordConfirmation;
            private readonly TextBox _dataPath;
            private readonly TextBox _adminPassword;
            private readonly TextBox _adminPasswordConfirmation;
            private readonly bool _requiresPfxConfirmation;
            private readonly bool _requiresAdminPassword;

            public string PfxPassword { get { return _pfxPassword.Text; } }
            public string DataPath { get { return _dataPath.Text.Trim(); } }
            public string AdminPassword { get { return _adminPassword == null ? null : _adminPassword.Text; } }

            public ServerSetupDialog(string dataPath, bool requiresPfxConfirmation, bool requiresAdminPassword)
            {
                _requiresPfxConfirmation = requiresPfxConfirmation;
                _requiresAdminPassword = requiresAdminPassword;
                Text = "إعداد خادم المؤسسة";
                StartPosition = FormStartPosition.CenterParent;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = false;
                MinimizeBox = false;
                RightToLeft = RightToLeft.Yes;
                RightToLeftLayout = true;
                Font = SystemFonts.MessageBoxFont;
                Width = 620;

                _pfxPassword = new TextBox { UseSystemPasswordChar = true, Dock = DockStyle.Fill };
                _pfxPasswordConfirmation = requiresPfxConfirmation
                    ? new TextBox { UseSystemPasswordChar = true, Dock = DockStyle.Fill }
                    : null;
                _dataPath = new TextBox { Text = dataPath, Dock = DockStyle.Fill, TextAlign = HorizontalAlignment.Left };
                _adminPassword = requiresAdminPassword
                    ? new TextBox { UseSystemPasswordChar = true, Dock = DockStyle.Fill }
                    : null;
                _adminPasswordConfirmation = requiresAdminPassword
                    ? new TextBox { UseSystemPasswordChar = true, Dock = DockStyle.Fill }
                    : null;

                var rows = new List<Control>();
                rows.Add(new Label
                {
                    Text = "أدخل كلمة مرور ملف الشهادة. إذا لزم تجديد الشهادة، سيبقى مفتاحها الخاص على هذا الكمبيوتر؛ انقل للهاتف ملف CA العام فقط.",
                    Dock = DockStyle.Fill,
                    TextAlign = ContentAlignment.MiddleRight,
                    AutoSize = false
                });
                rows.Add(LabeledInput("كلمة مرور PFX", _pfxPassword));
                if (_requiresPfxConfirmation)
                    rows.Add(LabeledInput("تأكيد كلمة مرور PFX", _pfxPasswordConfirmation));

                var pathPanel = new Panel { Dock = DockStyle.Fill };
                var browse = new Button { Text = "استعراض...", Dock = DockStyle.Right, Width = 105 };
                browse.Click += (s, e) =>
                {
                    using (var folder = new FolderBrowserDialog())
                    {
                        folder.Description = "اختر مجلد بيانات الخادم الحالي";
                        folder.ShowNewFolderButton = true;
                        var current = _dataPath.Text.Trim();
                        if (Directory.Exists(current)) folder.SelectedPath = current;
                        else if (Directory.Exists(Path.GetDirectoryName(current)))
                            folder.SelectedPath = Path.GetDirectoryName(current);
                        if (folder.ShowDialog(this) == DialogResult.OK) _dataPath.Text = folder.SelectedPath;
                    }
                };
                pathPanel.Controls.Add(_dataPath);
                pathPanel.Controls.Add(browse);
                rows.Add(LabeledInput("مجلد بيانات الخادم", pathPanel));

                if (_requiresAdminPassword)
                {
                    rows.Add(LabeledInput("كلمة مرور لوحة الإدارة (8 أحرف على الأقل)", _adminPassword));
                    rows.Add(LabeledInput("تأكيد كلمة مرور الإدارة", _adminPasswordConfirmation));
                }

                var buttons = new FlowLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    FlowDirection = FlowDirection.RightToLeft,
                    WrapContents = false
                };
                var confirm = new Button { Text = "متابعة", Width = 100, Height = 34 };
                confirm.Click += (s, e) =>
                {
                    if (!ValidateInput()) return;
                    DialogResult = DialogResult.OK;
                    Close();
                };
                var cancel = new Button { Text = "إلغاء", Width = 100, Height = 34, DialogResult = DialogResult.Cancel };
                buttons.Controls.Add(confirm);
                buttons.Controls.Add(cancel);
                rows.Add(buttons);

                var layout = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    Padding = new Padding(16),
                    ColumnCount = 1,
                    RowCount = rows.Count
                };
                for (var index = 0; index < rows.Count; index++)
                {
                    layout.RowStyles.Add(new RowStyle(SizeType.Absolute, rows[index] is Label ? 60 : 48));
                    layout.Controls.Add(rows[index], 0, index);
                }
                Controls.Add(layout);
                Height = 120 + rows.Count * 48;
                AcceptButton = confirm;
                CancelButton = cancel;
            }

            private bool ValidateInput()
            {
                if (String.IsNullOrWhiteSpace(_pfxPassword.Text) || _pfxPassword.Text.Length < 12)
                    return ShowValidationError("كلمة مرور PFX يجب أن تتكون من 12 حرفاً على الأقل.");
                if (_requiresPfxConfirmation && _pfxPassword.Text != _pfxPasswordConfirmation.Text)
                    return ShowValidationError("تأكيد كلمة مرور PFX غير مطابق.");
                if (String.IsNullOrWhiteSpace(_dataPath.Text))
                    return ShowValidationError("اختر مجلد بيانات الخادم.");
                try
                {
                    _dataPath.Text = Path.GetFullPath(_dataPath.Text.Trim());
                    if (File.Exists(_dataPath.Text))
                        return ShowValidationError("المسار المحدد ملف وليس مجلداً.");
                }
                catch (Exception ex)
                {
                    return ShowValidationError("مسار مجلد البيانات غير صالح: " + ex.Message);
                }
                if (_requiresAdminPassword)
                {
                    if (_adminPassword.Text.Length < 8)
                        return ShowValidationError("كلمة مرور لوحة الإدارة يجب أن تتكون من 8 أحرف على الأقل.");
                    if (_adminPassword.Text != _adminPasswordConfirmation.Text)
                        return ShowValidationError("تأكيد كلمة مرور الإدارة غير مطابق.");
                }
                return true;
            }

            private bool ShowValidationError(string message)
            {
                MessageBox.Show(this, message, "بيانات غير صالحة", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }

        private static string PromptPassword(string caption, int minimumLength)
        {
            using (var dialog = new Form())
            using (var password = new TextBox())
            using (var confirmation = new TextBox())
            using (var ok = new Button())
            using (var cancel = new Button())
            {
                dialog.Text = caption;
                dialog.Size = new Size(460, 220);
                dialog.StartPosition = FormStartPosition.CenterParent;
                dialog.RightToLeft = RightToLeft.Yes;
                dialog.RightToLeftLayout = true;
                password.UseSystemPasswordChar = true;
                confirmation.UseSystemPasswordChar = true;
                password.Dock = DockStyle.Fill;
                confirmation.Dock = DockStyle.Fill;
                ok.Text = "موافق";
                cancel.Text = "إلغاء";
                ok.Click += (s, e) =>
                {
                    if (password.Text.Length < minimumLength)
                    {
                        MessageBox.Show(dialog, "كلمة المرور يجب أن تتكون من " + minimumLength + " أحرف على الأقل.",
                            "كلمة مرور غير صالحة", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    if (password.Text != confirmation.Text)
                    {
                        MessageBox.Show(dialog, "تأكيد كلمة المرور غير مطابق.",
                            "كلمة مرور غير صالحة", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    dialog.DialogResult = DialogResult.OK;
                    dialog.Close();
                };
                cancel.DialogResult = DialogResult.Cancel;
                var layout = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    Padding = new Padding(12),
                    ColumnCount = 1,
                    RowCount = 4
                };
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
                layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                layout.Controls.Add(LabeledInput("كلمة المرور", password), 0, 0);
                layout.Controls.Add(LabeledInput("تأكيد كلمة المرور", confirmation), 0, 1);
                var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
                buttons.Controls.Add(ok);
                buttons.Controls.Add(cancel);
                layout.Controls.Add(buttons, 0, 2);
                dialog.Controls.Add(layout);
                dialog.AcceptButton = ok;
                dialog.CancelButton = cancel;
                return dialog.ShowDialog() == DialogResult.OK ? password.Text : null;
            }
        }

        private sealed class NetworkAdapterOption
        {
            public NetworkInterface Adapter { get; private set; }

            public NetworkAdapterOption(NetworkInterface adapter)
            {
                Adapter = adapter;
            }

            public override string ToString()
            {
                return Adapter.Name + " (" + Adapter.NetworkInterfaceType + ")";
            }
        }

        public MainForm()
        {
            Text = "عقلي الثاني - إدارة المؤسسة";
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(920, 680);
            Size = new Size(1180, 820);
            RightToLeft = RightToLeft.Yes;
            RightToLeftLayout = true;
            Font = new Font("Segoe UI", 10F);
            BuildLogin();
        }

        private void BuildLogin()
        {
            var page = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24), ColumnCount = 1, RowCount = 2 };
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 110));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var title = new Label
            {
                Text = "إدارة المؤسسة على هذا الكمبيوتر",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.BottomCenter,
                Font = new Font(Font.FontFamily, 22F, FontStyle.Bold)
            };
            _launcherIcons = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(16),
                WrapContents = true
            };
            var networkButton = new Button
            {
                Name = "network",
                AccessibleName = "Network",
                Text = "🌐\r\nNetwork",
                Width = 190,
                Height = 140,
                Font = new Font(Font.FontFamily, 15F, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter
            };
            networkButton.Click += (s, e) => ShowNetworkSettings();
            _launcherIcons.Controls.Add(networkButton);
            var updatesButton = new Button
            {
                Name = "app-updates",
                AccessibleName = "تحديث التطبيقات",
                Text = "🔄\r\nتحديث التطبيقات",
                Width = 190,
                Height = 140,
                Font = new Font(Font.FontFamily, 15F, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter
            };
            updatesButton.Click += (s, e) => ShowAppUpdates();
            _launcherIcons.Controls.Add(updatesButton);
            page.Controls.Add(title, 0, 0);
            page.Controls.Add(_launcherIcons, 0, 1);
            InitializeNetworkSettingsDialog();
            Controls.Add(page);
        }

        private void ShowAppUpdates()
        {
            var root = FindProjectRoot();
            if (root == null)
            {
                MessageBox.Show(this, "تعذر العثور على مجلد المشروع.", "تحديث التطبيقات",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            using (var dialog = new AppUpdatesDialog(root))
                dialog.ShowDialog(this);
        }

        private sealed class AppUpdatesDialog : Form
        {
            private const string Repository = "youtup66-bit/second-mind-app";
            private const string PagesWorkflowUrl = "https://github.com/youtup66-bit/second-mind-app/actions/workflows/pages.yml";
            private const string AndroidWorkflowUrl = "https://github.com/youtup66-bit/second-mind-app/actions/workflows/android.yml";
            private readonly string _root;
            private readonly ComboBox _branch;
            private readonly DataGridView _history;
            private readonly DataGridView _apkHistory;
            private readonly Label _status;

            public AppUpdatesDialog(string root)
            {
                _root = root;
                Text = "تحديث التطبيقات";
                StartPosition = FormStartPosition.CenterParent;
                MinimumSize = new Size(850, 560);
                Size = new Size(1050, 680);
                RightToLeft = RightToLeft.Yes;
                RightToLeftLayout = true;
                Font = SystemFonts.MessageBoxFont;

                var layout = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    Padding = new Padding(18),
                    ColumnCount = 1,
                    RowCount = 4
                };
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
                layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 112));

                var intro = new Label
                {
                    Dock = DockStyle.Fill,
                    TextAlign = ContentAlignment.MiddleRight,
                    Text = "سجل تغييرات التطبيق بحسب التاريخ. نشر الويب يحدّث الملفات التي يجلبها APK؛ أما تغيير Android الأصلي فيحتاج APK جديداً وتأكيد التثبيت على الهاتف."
                };
                var historyActions = new FlowLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    FlowDirection = FlowDirection.RightToLeft,
                    WrapContents = false
                };
                _branch = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
                _branch.Items.AddRange(new object[] { "dev", "main" });
                _branch.SelectedIndex = 0;
                _branch.SelectedIndexChanged += async (s, e) => await LoadHistoryAsync();
                var refresh = new Button { Text = "تحديث السجل", Width = 125, Height = 34 };
                refresh.Click += async (s, e) => await LoadHistoryAsync();
                var currentVersion = GetCurrentWebVersion();
                historyActions.Controls.Add(new Label
                {
                    Text = "نسخة الويب في هذا المجلد: " + currentVersion,
                    AutoSize = true,
                    TextAlign = ContentAlignment.MiddleCenter,
                    Padding = new Padding(8, 8, 8, 0)
                });
                historyActions.Controls.Add(_branch);
                historyActions.Controls.Add(refresh);

                _history = new DataGridView
                {
                    Dock = DockStyle.Fill,
                    ReadOnly = true,
                    AllowUserToAddRows = false,
                    AllowUserToDeleteRows = false,
                    AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                    RightToLeft = RightToLeft.Yes,
                    SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                    MultiSelect = false,
                    RowHeadersVisible = false
                };
                _history.Columns.Add(new DataGridViewTextBoxColumn { Name = "date", HeaderText = "التاريخ", FillWeight = 22 });
                _history.Columns.Add(new DataGridViewTextBoxColumn { Name = "commit", HeaderText = "المعرّف", FillWeight = 15 });
                _history.Columns.Add(new DataGridViewTextBoxColumn { Name = "message", HeaderText = "التحديث", FillWeight = 63 });
                _apkHistory = new DataGridView
                {
                    Dock = DockStyle.Fill,
                    ReadOnly = true,
                    AllowUserToAddRows = false,
                    AllowUserToDeleteRows = false,
                    AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                    RightToLeft = RightToLeft.Yes,
                    SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                    MultiSelect = false,
                    RowHeadersVisible = false
                };
                _apkHistory.Columns.Add(new DataGridViewTextBoxColumn { Name = "apk-date", HeaderText = "تاريخ الرفع", FillWeight = 20 });
                _apkHistory.Columns.Add(new DataGridViewTextBoxColumn { Name = "apk-release", HeaderText = "الإصدار", FillWeight = 20 });
                _apkHistory.Columns.Add(new DataGridViewTextBoxColumn { Name = "apk-notes", HeaderText = "ملاحظات", FillWeight = 45 });
                _apkHistory.Columns.Add(new DataGridViewTextBoxColumn { Name = "apk-size", HeaderText = "الحجم", FillWeight = 15 });
                var historyTabs = new TabControl { Dock = DockStyle.Fill };
                var webHistoryTab = new TabPage("تاريخ الويب من GitHub");
                webHistoryTab.Controls.Add(_history);
                var apkHistoryTab = new TabPage("ملفات APK على الخادم");
                apkHistoryTab.Controls.Add(_apkHistory);
                historyTabs.TabPages.Add(webHistoryTab);
                historyTabs.TabPages.Add(apkHistoryTab);

                var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
                footer.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
                footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                var publishActions = new FlowLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    FlowDirection = FlowDirection.RightToLeft,
                    WrapContents = false
                };
                var uploadApk = new Button { Text = "رفع APK إلى الخادم", Width = 165, Height = 36 };
                uploadApk.Click += async (s, e) => await UploadApkAsync();
                var refreshApk = new Button { Text = "سجل APK الداخلي", Width = 140, Height = 36 };
                refreshApk.Click += async (s, e) => await LoadApkHistoryAsync();
                var publishWeb = new Button { Text = "نشر تحديث الويب للـAPK", Width = 205, Height = 36 };
                publishWeb.Click += async (s, e) => await PublishWebUpdateAsync();
                var buildApk = new Button { Text = "بناء APK جديد", Width = 155, Height = 36 };
                buildApk.Click += (s, e) => OpenAndroidBuild();
                publishActions.Controls.Add(uploadApk);
                publishActions.Controls.Add(refreshApk);
                publishActions.Controls.Add(publishWeb);
                publishActions.Controls.Add(buildApk);
                _status = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, AutoEllipsis = true };
                footer.Controls.Add(publishActions, 0, 0);
                footer.Controls.Add(_status, 0, 1);

                layout.Controls.Add(intro, 0, 0);
                layout.Controls.Add(historyActions, 0, 1);
                layout.Controls.Add(historyTabs, 0, 2);
                layout.Controls.Add(footer, 0, 3);
                Controls.Add(layout);
                Shown += async (s, e) => await LoadHistoryAsync();
            }

            private string GetCurrentWebVersion()
            {
                try
                {
                    var source = File.ReadAllText(Path.Combine(_root, "sw.js"));
                    var match = System.Text.RegularExpressions.Regex.Match(source, @"const VERSION = (\d+)");
                    return match.Success ? match.Groups[1].Value : "غير معروف";
                }
                catch (Exception ex)
                {
                    return "تعذرت القراءة: " + ex.Message;
                }
            }

            private async Task UploadApkAsync()
            {
                using (var picker = new OpenFileDialog())
                {
                    picker.Title = "اختر APK المبني للتوزيع";
                    picker.Filter = "Android APK (*.apk)|*.apk";
                    picker.CheckFileExists = true;
                    if (picker.ShowDialog(this) != DialogResult.OK) return;
                    var file = new FileInfo(picker.FileName);
                    if (file.Length < 4 || file.Length > 200L * 1024 * 1024)
                    {
                        _status.Text = "حجم APK يجب أن يكون أقل من 200 ميجابايت.";
                        return;
                    }

                    var channel = Convert.ToString(_branch.SelectedItem ?? "dev");
                    var releaseName = Prompt("اسم هذا الإصدار كما سيظهر على الهاتف", Path.GetFileNameWithoutExtension(file.Name));
                    if (releaseName == null) return;
                    var notes = Prompt("ملاحظات الإصدار (اختياري)", "") ?? "";
                    var password = PromptPassword("كلمة مرور لوحة إدارة الخادم لرفع APK", 8);
                    if (password == null) return;

                    _status.Text = "أسجّل الدخول إلى الخادم المحلي...";
                    try
                    {
                        var port = Int32.Parse(GetSavedPort("http-port.txt", 8081));
                        using (var client = new HttpClient
                        {
                            BaseAddress = new Uri("http://127.0.0.1:" + port + "/"),
                            Timeout = TimeSpan.FromMinutes(10)
                        })
                        {
                            var serializer = new JavaScriptSerializer();
                            using (var loginResponse = await client.PostAsync("admin/api/login",
                                new StringContent(serializer.Serialize(new Dictionary<string, object> { { "password", password } }),
                                    Encoding.UTF8, "application/json")))
                            {
                                password = null;
                                var loginText = await loginResponse.Content.ReadAsStringAsync();
                                if (!loginResponse.IsSuccessStatusCode)
                                    throw new InvalidOperationException("تعذّر تسجيل الدخول إلى لوحة الخادم: " + loginText);
                                var loginData = serializer.DeserializeObject(loginText) as Dictionary<string, object>;
                                var token = loginData != null && loginData.ContainsKey("token")
                                    ? Convert.ToString(loginData["token"])
                                    : "";
                                if (String.IsNullOrWhiteSpace(token))
                                    throw new InvalidOperationException("لم يُرجع الخادم رمز دخول.");
                                client.DefaultRequestHeaders.Authorization =
                                    new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                            }

                            _status.Text = "جارٍ رفع APK إلى الخادم الداخلي...";
                            using (var stream = File.OpenRead(file.FullName))
                            using (var content = new StreamContent(stream, 64 * 1024))
                            using (var request = new HttpRequestMessage(HttpMethod.Post, "admin/api/app-updates"))
                            {
                                content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(
                                    "application/vnd.android.package-archive");
                                content.Headers.ContentLength = file.Length;
                                request.Content = content;
                                request.Headers.Add("X-Aqli-Channel", channel);
                                request.Headers.Add("X-Aqli-Release",
                                    Convert.ToBase64String(Encoding.UTF8.GetBytes(releaseName.Trim())));
                                request.Headers.Add("X-Aqli-Notes",
                                    Convert.ToBase64String(Encoding.UTF8.GetBytes(notes)));
                                using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead))
                                {
                                    var responseText = await response.Content.ReadAsStringAsync();
                                    if (!response.IsSuccessStatusCode)
                                    {
                                        var errorData = serializer.DeserializeObject(responseText) as Dictionary<string, object>;
                                        var message = errorData != null && errorData.ContainsKey("error")
                                            ? Convert.ToString(errorData["error"])
                                            : responseText;
                                        throw new InvalidOperationException("فشل رفع APK (" +
                                            (int)response.StatusCode + "): " + message);
                                    }
                                    var responseData = serializer.DeserializeObject(responseText) as Dictionary<string, object>;
                                    var release = responseData != null && responseData.ContainsKey("release")
                                        ? responseData["release"] as Dictionary<string, object>
                                        : null;
                                    if (release == null) throw new InvalidOperationException("لم يؤكد الخادم حفظ APK.");
                                    AddApkHistoryRow(release);
                                    _status.Text = "رُفع الإصدار " + releaseName + " إلى قناة " + channel +
                                        ". سيظهر للتطبيقات المطابقة عند فحص التحديث عبر الشبكة الداخلية.";
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        password = null;
                        _status.Text = "تعذّر رفع APK: " + ex.Message;
                    }
                }
            }

            private async Task LoadApkHistoryAsync()
            {
                var password = PromptPassword("كلمة مرور لوحة إدارة الخادم لعرض سجل APK", 8);
                if (password == null) return;
                _status.Text = "جارٍ تحميل سجل APK من الخادم...";
                try
                {
                    var port = Int32.Parse(GetSavedPort("http-port.txt", 8081));
                    using (var client = new HttpClient
                    {
                        BaseAddress = new Uri("http://127.0.0.1:" + port + "/"),
                        Timeout = TimeSpan.FromSeconds(20)
                    })
                    {
                        var serializer = new JavaScriptSerializer();
                        using (var loginResponse = await client.PostAsync("admin/api/login",
                            new StringContent(serializer.Serialize(new Dictionary<string, object> { { "password", password } }),
                                Encoding.UTF8, "application/json")))
                        {
                            password = null;
                            var loginText = await loginResponse.Content.ReadAsStringAsync();
                            if (!loginResponse.IsSuccessStatusCode)
                                throw new InvalidOperationException("تعذّر تسجيل الدخول إلى لوحة الخادم: " + loginText);
                            var loginData = serializer.DeserializeObject(loginText) as Dictionary<string, object>;
                            var token = loginData != null && loginData.ContainsKey("token")
                                ? Convert.ToString(loginData["token"])
                                : "";
                            if (String.IsNullOrWhiteSpace(token))
                                throw new InvalidOperationException("لم يُرجع الخادم رمز دخول.");
                            client.DefaultRequestHeaders.Authorization =
                                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                        }

                        var responseText = await client.GetStringAsync("admin/api/app-updates");
                        var responseData = serializer.DeserializeObject(responseText) as Dictionary<string, object>;
                        var channels = responseData != null && responseData.ContainsKey("releases")
                            ? responseData["releases"] as Dictionary<string, object>
                            : null;
                        if (channels == null) throw new InvalidOperationException("صيغة سجل APK غير متوقعة.");
                        _apkHistory.Rows.Clear();
                        var channel = Convert.ToString(_branch.SelectedItem ?? "dev");
                        var releases = channels.ContainsKey(channel) ? channels[channel] as IEnumerable : null;
                        if (releases != null)
                        {
                            foreach (var item in releases)
                            {
                                var release = item as Dictionary<string, object>;
                                if (release != null) AddApkHistoryRow(release);
                            }
                        }
                        _status.Text = "عُرض سجل APK لقناة " + channel + " (آخر 50 إصداراً؛ تُحتفظ ملفات أحدث 5 إصدارات).";
                    }
                }
                catch (Exception ex)
                {
                    _status.Text = "تعذّر تحميل سجل APK: " + ex.Message;
                }
                finally
                {
                    password = null;
                }
            }

            private void AddApkHistoryRow(Dictionary<string, object> release)
            {
                var date = release.ContainsKey("uploadedAt") ? Convert.ToInt64(release["uploadedAt"]) : 0;
                var displayDate = date > 0
                    ? DateTimeOffset.FromUnixTimeMilliseconds(date).LocalDateTime.ToString("yyyy-MM-dd HH:mm")
                    : "";
                var name = release.ContainsKey("releaseName") ? Convert.ToString(release["releaseName"]) : "";
                var notes = release.ContainsKey("notes") ? Convert.ToString(release["notes"]) : "";
                var bytes = release.ContainsKey("size") ? Convert.ToInt64(release["size"]) : 0;
                var size = bytes >= 1024 * 1024
                    ? (bytes / (1024d * 1024d)).ToString("0.0") + " MB"
                    : (bytes / 1024d).ToString("0") + " KB";
                _apkHistory.Rows.Add(displayDate, name, notes, size);
            }

            private async Task LoadHistoryAsync()
            {
                var branch = Convert.ToString(_branch.SelectedItem ?? "dev");
                _status.Text = "جارٍ تحميل سجل التغييرات...";
                try
                {
                    using (var client = new HttpClient { BaseAddress = new Uri("https://api.github.com/") })
                    {
                        client.DefaultRequestHeaders.UserAgent.ParseAdd("AqliSecond-Updates/1.0");
                        var url = "repos/" + Repository + "/commits?sha=" + Uri.EscapeDataString(branch) +
                            "&path=sw.js&per_page=50";
                        using (var response = await client.GetAsync(url))
                        {
                            var body = await response.Content.ReadAsStringAsync();
                            if (!response.IsSuccessStatusCode)
                                throw new InvalidOperationException("GitHub أعاد الحالة " + (int)response.StatusCode + ": " + body);
                            var commits = new JavaScriptSerializer().DeserializeObject(body) as IEnumerable;
                            if (commits == null) throw new InvalidOperationException("صيغة سجل GitHub غير متوقعة.");
                            _history.Rows.Clear();
                            var count = 0;
                            foreach (var item in commits)
                            {
                                var commit = item as Dictionary<string, object>;
                                var details = commit == null ? null : commit["commit"] as Dictionary<string, object>;
                                var committer = details == null ? null : details["committer"] as Dictionary<string, object>;
                                var dateText = committer == null ? "" : Convert.ToString(committer["date"]);
                                var message = details == null ? "" : Convert.ToString(details["message"]);
                                var sha = commit == null ? "" : Convert.ToString(commit["sha"]);
                                DateTime date;
                                var displayDate = DateTime.TryParse(dateText, out date)
                                    ? date.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
                                    : dateText;
                                _history.Rows.Add(displayDate, sha.Length > 7 ? sha.Substring(0, 7) : sha,
                                    message.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "");
                                count++;
                            }
                            _status.Text = "آخر " + count + " تغييرات على sw.js في الفرع " + branch +
                                ". يحدّث هذا السجل من GitHub؛ يلزم اتصال بالإنترنت.";
                        }
                    }
                }
                catch (Exception ex)
                {
                    _status.Text = "تعذر تحميل سجل التحديثات: " + ex.Message;
                }
            }

            private async Task PublishWebUpdateAsync()
            {
                if (MessageBox.Show(this,
                    "سيُشغّل سير عمل Deploy Pages لنشر أحدث ملفات main وdev الموجودة على GitHub. لن ينشر تغييرات لم تُرفع إلى GitHub. بعد نجاح النشر، افتح APK واضغط «تحديث التطبيق» لتنزيل ملفات الواجهة. لا يثبّت هذا APK أصلياً جديداً.",
                    "نشر تحديث الويب", MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes)
                    return;

                _status.Text = "أتحقق من GitHub CLI...";
                try
                {
                    var auth = await RunGitHubCliAsync("auth status");
                    if (auth.Item1 != 0)
                    {
                        OpenUrl(PagesWorkflowUrl);
                        _status.Text = "لم يُشغّل GitHub CLI النشر. افتح سير عمل Deploy Pages وسجّل الدخول ثم اضغط Run workflow.";
                        return;
                    }
                    var run = await RunGitHubCliAsync("workflow run pages.yml --repo " + Repository + " --ref main");
                    if (run.Item1 != 0)
                    {
                        OpenUrl(PagesWorkflowUrl);
                        throw new InvalidOperationException(String.IsNullOrWhiteSpace(run.Item3) ? run.Item2 : run.Item3);
                    }
                    OpenUrl(PagesWorkflowUrl);
                    _status.Text = "بدأ النشر إلى GitHub Pages. بعد اكتماله، افتح APK واضغط «تحديث التطبيق».";
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    OpenUrl(PagesWorkflowUrl);
                    _status.Text = "GitHub CLI غير مثبت. افتح سير عمل Deploy Pages وشغّله من GitHub.";
                }
                catch (Exception ex)
                {
                    _status.Text = "تعذّر بدء النشر: " + ex.Message;
                }
            }

            private async Task<Tuple<int, string, string>> RunGitHubCliAsync(string arguments)
            {
                var start = new ProcessStartInfo
                {
                    FileName = "gh",
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var process = new Process { StartInfo = start })
                {
                    process.Start();
                    var output = process.StandardOutput.ReadToEndAsync();
                    var error = process.StandardError.ReadToEndAsync();
                    await Task.Run(() => process.WaitForExit());
                    return Tuple.Create(process.ExitCode, await output, await error);
                }
            }

            private void OpenAndroidBuild()
            {
                OpenUrl(AndroidWorkflowUrl);
                _status.Text = "يفتح سير عمل Android. بعد اكتمال البناء نزّل APK وثبّته على الهاتف؛ سيطلب Android تأكيد التثبيت.";
            }

            private static void OpenUrl(string url)
            {
                Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            }
        }

        private void InitializeNetworkSettingsDialog()
        {
            _networkAdapter = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
            _serverAddress = new TextBox { ReadOnly = true, Dock = DockStyle.Fill, TextAlign = HorizontalAlignment.Left };
            _serverMacAddress = new TextBox { ReadOnly = true, Dock = DockStyle.Fill, TextAlign = HorizontalAlignment.Left };
            _serverDnsName = new TextBox { Text = GetDefaultServerDnsName(), Dock = DockStyle.Fill, TextAlign = HorizontalAlignment.Left };
            _httpPort = new TextBox { Text = GetSavedPort("http-port.txt", 8081), Dock = DockStyle.Fill, TextAlign = HorizontalAlignment.Left };
            _httpsPort = new TextBox { Text = GetSavedPort("https-port.txt", 8443), Dock = DockStyle.Fill, TextAlign = HorizontalAlignment.Left };
            _serverUrl = new TextBox { Dock = DockStyle.Fill, TextAlign = HorizontalAlignment.Left };
            _password = new TextBox { UseSystemPasswordChar = true, Dock = DockStyle.Fill };
            _loginStatus = new Label { Dock = DockStyle.Fill, ForeColor = Color.Firebrick, TextAlign = ContentAlignment.TopCenter };
            _networkDetails = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = Color.DimGray,
                AutoEllipsis = true
            };
            _networkAdapter.SelectedIndexChanged += (s, e) => UpdateNetworkAdapterDetails();
            _httpPort.TextChanged += (s, e) => UpdateLocalAdminAddress();
            _password.KeyDown += async (s, e) => { if (e.KeyCode == Keys.Enter) await LoginAsync(); };

            var adapterPicker = new Panel { Dock = DockStyle.Fill, RightToLeft = RightToLeft.Yes };
            var refreshAdapters = new Button { Text = "تحديث البطاقات", Dock = DockStyle.Left, Width = 125 };
            refreshAdapters.Click += (s, e) => RefreshNetworkAdapters();
            adapterPicker.Controls.Add(_networkAdapter);
            adapterPicker.Controls.Add(refreshAdapters);

            var dialog = new Form
            {
                Text = "Network - إعدادات الشبكة",
                StartPosition = FormStartPosition.CenterParent,
                MinimumSize = new Size(850, 620),
                Size = new Size(920, 720),
                RightToLeft = RightToLeft.Yes,
                RightToLeftLayout = true,
                Font = Font
            };
            var tabs = new TabControl { Dock = DockStyle.Fill };
            tabs.TabPages.Add(BuildNetworkConnectionTab());
            tabs.TabPages.Add(BuildNetworkSettingsTab(adapterPicker));
            dialog.Controls.Add(tabs);

            dialog.FormClosing += (s, e) =>
            {
                if (e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    dialog.Hide();
                }
            };
            _networkSettingsDialog = dialog;
            UpdateLocalAdminAddress();
            RefreshNetworkAdapters();
        }

        private TabPage BuildNetworkSettingsTab(Panel adapterPicker)
        {
            var tab = new TabPage("إعداد الشبكة");
            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(18),
                ColumnCount = 1,
                RowCount = 8
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var addressField = LabeledInput("IPv4 الحالي", _serverAddress);
            var macField = LabeledInput("MAC", _serverMacAddress);
            var dnsField = LabeledInput("اسم DNS الداخلي", _serverDnsName);
            var portsField = BuildPortsInput();
            var intro = new Label
            {
                Text = "اختر بطاقة الشبكة واعرض إعداداتها. تبقى إعدادات Windows على DHCP ولا يغيّر التطبيق الراوتر.",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight
            };
            var note = new Label
            {
                Text = "للتجربة من دون إعداد DNS في الراوتر، استخدم عنوان IPv4 الحالي على الأجهزة داخل الشبكة.",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = Color.DimGray
            };
            layout.Controls.Add(intro, 0, 0);
            layout.Controls.Add(LabeledInput("بطاقة الشبكة", adapterPicker), 0, 1);
            layout.Controls.Add(_networkDetails, 0, 2);
            layout.Controls.Add(addressField, 0, 3);
            layout.Controls.Add(macField, 0, 4);
            layout.Controls.Add(dnsField, 0, 5);
            layout.Controls.Add(portsField, 0, 6);
            layout.Controls.Add(note, 0, 7);
            tab.Controls.Add(layout);
            return tab;
        }

        private TabPage BuildNetworkConnectionTab()
        {
            var tab = new TabPage("الاتصال والخادم");
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 1, RowCount = 6 };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var intro = new Label
            {
                Text = "اتصل بلوحة الخادم أو أدر تشغيل خادم هذا الكمبيوتر.",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight
            };
            var connect = new Button { Text = "اتصال بلوحة الخادم", Dock = DockStyle.Fill, Height = 42 };
            connect.Click += async (s, e) => await LoginAsync();
            var hostActions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
            var setupHost = new Button { Text = "إعداد وتشغيل الخادم", Width = 190, Height = 40 };
            setupHost.Click += async (s, e) =>
            {
                setupHost.Enabled = false;
                try
                {
                    RefreshNetworkAdapters();
                    await RunServerSetupAsync(_serverAddress.Text.Trim(),
                        _serverDnsName.Text.Trim(), _httpPort.Text.Trim(), _httpsPort.Text.Trim());
                }
                finally
                {
                    setupHost.Enabled = true;
                }
            };
            var startHost = new Button { Text = "تشغيل الخادم", Width = 145, Height = 40 };
            startHost.Click += (s, e) => RunHostScript("Start-ServerTask.ps1");
            var stopHost = new Button { Text = "إيقاف الخادم", Width = 145, Height = 40 };
            stopHost.Click += (s, e) => RunHostScript("Stop-ServerTask.ps1");
            hostActions.Controls.Add(setupHost);
            hostActions.Controls.Add(startHost);
            hostActions.Controls.Add(stopHost);

            layout.Controls.Add(intro, 0, 0);
            layout.Controls.Add(LabeledInput("عنوان لوحة الإدارة", _serverUrl), 0, 1);
            layout.Controls.Add(LabeledInput("كلمة مرور لوحة الإدارة", _password), 0, 2);
            layout.Controls.Add(connect, 0, 3);
            layout.Controls.Add(hostActions, 0, 4);
            layout.Controls.Add(_loginStatus, 0, 5);
            tab.Controls.Add(layout);
            return tab;
        }

        private void ShowNetworkSettings()
        {
            if (_networkSettingsDialog == null || _networkSettingsDialog.IsDisposed)
                InitializeNetworkSettingsDialog();
            _networkSettingsDialog.ShowDialog(this);
        }

        private Control BuildPortsInput()
        {
            var row = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false
            };
            row.Controls.Add(new Label { Text = "HTTPS للأجهزة", Width = 135, Height = 32, TextAlign = ContentAlignment.MiddleRight });
            _httpsPort.Width = 100;
            row.Controls.Add(_httpsPort);
            row.Controls.Add(new Label { Text = "HTTP للإدارة المحلية", Width = 170, Height = 32, TextAlign = ContentAlignment.MiddleRight });
            _httpPort.Width = 100;
            row.Controls.Add(_httpPort);
            return LabeledInput("منافذ الخادم", row);
        }

        private void RefreshNetworkAdapters()
        {
            var previous = _networkAdapter.SelectedItem as NetworkAdapterOption;
            var preferredAdapterId = previous == null ? _selectedAdapterId : previous.Adapter.Id;
            _networkAdapter.BeginUpdate();
            _networkAdapter.Items.Clear();
            _selectedAdapterId = preferredAdapterId;
            NetworkAdapterOption defaultAdapter = null;
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up ||
                    adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    adapter.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                    continue;

                var hasIpv4 = false;
                foreach (var address in adapter.GetIPProperties().UnicastAddresses)
                {
                    if (address.Address.AddressFamily == AddressFamily.InterNetwork &&
                        !IPAddress.IsLoopback(address.Address) &&
                        !address.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                    {
                        hasIpv4 = true;
                        break;
                    }
                }
                if (!hasIpv4) continue;

                var option = new NetworkAdapterOption(adapter);
                _networkAdapter.Items.Add(option);
                if (preferredAdapterId == adapter.Id)
                    _networkAdapter.SelectedItem = option;
                if (defaultAdapter == null && adapter.GetIPProperties().GatewayAddresses.Count > 0)
                    defaultAdapter = option;
            }
            if (_networkAdapter.SelectedIndex < 0 && defaultAdapter != null)
                _networkAdapter.SelectedItem = defaultAdapter;
            if (_networkAdapter.SelectedIndex < 0 && _networkAdapter.Items.Count > 0)
                _networkAdapter.SelectedIndex = 0;
            _networkAdapter.EndUpdate();
            UpdateNetworkAdapterDetails();
        }

        private void UpdateNetworkAdapterDetails()
        {
            var option = _networkAdapter.SelectedItem as NetworkAdapterOption;
            _serverAddress.Clear();
            _serverMacAddress.Clear();
            _networkDetails.Text = "اختر بطاقة شبكة متصلة لعرض إعداداتها وحجزها عبر DHCP.";
            _selectedAdapterUsesDhcp = false;
            if (option == null)
            {
                _selectedAdapterId = null;
                return;
            }

            var adapter = option.Adapter;
            _selectedAdapterId = adapter.Id;
            var properties = adapter.GetIPProperties();
            var ipv4 = properties.GetIPv4Properties();
            _selectedAdapterUsesDhcp = ipv4 != null && ipv4.IsDhcpEnabled;
            foreach (var address in properties.UnicastAddresses)
            {
                if (address.Address.AddressFamily != AddressFamily.InterNetwork ||
                    IPAddress.IsLoopback(address.Address) ||
                    address.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                    continue;
                _serverAddress.Text = address.Address.ToString();
                break;
            }

            var mac = adapter.GetPhysicalAddress().GetAddressBytes();
            _serverMacAddress.Text = mac.Length == 0 ? "" : BitConverter.ToString(mac).Replace('-', ':');
            var mask = "";
            foreach (var address in properties.UnicastAddresses)
                if (address.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address.Address))
                {
                    mask = address.IPv4Mask.ToString();
                    break;
                }
            var gateways = new List<string>();
            foreach (var gateway in properties.GatewayAddresses)
                if (gateway.Address.AddressFamily == AddressFamily.InterNetwork)
                    gateways.Add(gateway.Address.ToString());
            var dnsServers = new List<string>();
            foreach (var dns in properties.DnsAddresses)
                if (dns.AddressFamily == AddressFamily.InterNetwork)
                    dnsServers.Add(dns.ToString());
            _networkDetails.Text = "DHCP: " + (_selectedAdapterUsesDhcp ? "مفعّل" : "غير مفعّل") +
                "    القناع: " + (String.IsNullOrEmpty(mask) ? "غير متاح" : mask) +
                "    البوابة: " + (gateways.Count == 0 ? "غير متاحة" : String.Join(", ", gateways)) +
                "    DNS: " + (dnsServers.Count == 0 ? "غير متاح" : String.Join(", ", dnsServers));
        }

        private void UpdateLocalAdminAddress()
        {
            int port;
            if (Int32.TryParse(_httpPort.Text, out port) && port > 0 && port <= 65535)
                _serverUrl.Text = "http://127.0.0.1:" + port;
        }

        private static string ServerDnsSettingsPath()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AqliSecond", "server-dns-name.txt");
        }

        private static string GetSavedPort(string fileName, int fallback)
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AqliSecond", fileName);
            int port;
            return File.Exists(path) && Int32.TryParse(File.ReadAllText(path).Trim(), out port) &&
                port > 0 && port <= 65535 ? port.ToString() : fallback.ToString();
        }

        private static string SettingsFilePath(string fileName)
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AqliSecond", fileName);
        }

        private static string GetDefaultServerDnsName()
        {
            var settingsPath = ServerDnsSettingsPath();
            if (File.Exists(settingsPath))
            {
                var savedName = File.ReadAllText(settingsPath).Trim();
                if (IsUsableServerDnsName(savedName)) return savedName.ToLowerInvariant();
            }
            return "aqli-server.internal";
        }

        private static bool IsUsableServerDnsName(string value)
        {
            return !String.IsNullOrWhiteSpace(value) && value.Length <= 253 &&
                value.IndexOf('.') > 0 && Uri.CheckHostName(value) == UriHostNameType.Dns;
        }

        private static bool IsUsableServerAddress(string value)
        {
            IPAddress address;
            if (!IPAddress.TryParse(value, out address) ||
                address.AddressFamily != AddressFamily.InterNetwork ||
                IPAddress.IsLoopback(address) ||
                address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                return false;
            var firstOctet = address.GetAddressBytes()[0];
            return !address.Equals(IPAddress.Any) && firstOctet > 0 && firstOctet < 224;
        }

        private static Control LabeledInput(string caption, Control input)
        {
            var panel = new Panel { Dock = DockStyle.Fill, RightToLeft = RightToLeft.Yes };
            var label = new Label
            {
                Text = caption,
                Dock = DockStyle.Right,
                Width = 330,
                TextAlign = ContentAlignment.MiddleRight
            };
            panel.Controls.Add(input);
            panel.Controls.Add(label);
            return panel;
        }

        private void RunHostScript(string scriptName)
        {
            if (scriptName == "Stop-ServerTask.ps1" &&
                MessageBox.Show("سيؤدي هذا إلى قطع اتصال أجهزة المؤسسة بالخادم. هل تريد المتابعة؟", "إيقاف الخادم",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            {
                return;
            }

            var scriptPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, scriptName);
            if (!File.Exists(scriptPath))
            {
                MessageBox.Show("ملف إدارة الخادم غير موجود: " + scriptPath, "إدارة الخادم", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + scriptPath + "\"",
                    WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory,
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Normal
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "تعذر تشغيل أداة إدارة الخادم", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async Task RunServerSetupAsync(string serverAddress, string dnsName,
            string httpPortText, string httpsPortText)
        {
            if (!_selectedAdapterUsesDhcp)
            {
                MessageBox.Show("بطاقة الشبكة المختارة ليست مضبوطة على DHCP. هذا التطبيق لا يغيّر إعداد Windows؛ فعّل DHCP للبطاقة ثم احجز العنوان في الراوتر.",
                    "DHCP غير مفعّل", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            IPAddress address;
            if (!IPAddress.TryParse(serverAddress, out address) ||
                address.AddressFamily != AddressFamily.InterNetwork ||
                IPAddress.IsLoopback(address) ||
                address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
            {
                MessageBox.Show("اختر بطاقة تعرض عنوان IPv4 صالحاً، ثم احجز العنوان الحالي في الراوتر.",
                    "عنوان الخادم غير صالح", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            var firstOctet = address.GetAddressBytes()[0];
            if (address.Equals(IPAddress.Any) || firstOctet == 0 || firstOctet >= 224 ||
                !IsUsableServerAddress(address.ToString()))
            {
                MessageBox.Show("بطاقة الشبكة لا تعرض عنوان IPv4 صالحاً. حدّث بيانات الشبكة بعد تجديد DHCP.",
                    "عنوان IPv4 غير متاح", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!IsUsableServerDnsName(dnsName))
            {
                MessageBox.Show("أدخل اسم DNS داخليًا كاملًا، مثل aqli-server.internal، وأنشئ له سجل A في DNS يشير إلى عنوان الخادم.",
                    "اسم DNS غير صالح", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            dnsName = dnsName.ToLowerInvariant();
            if (String.IsNullOrWhiteSpace(_serverMacAddress.Text) ||
                _serverMacAddress.Text.Replace(":", "").Replace("-", "").Length != 12)
            {
                MessageBox.Show("تعذر قراءة عنوان MAC لبطاقة الشبكة. اختر بطاقة Wi-Fi أو Ethernet فعلية.",
                    "عنوان MAC غير متاح", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            int httpPort, httpsPort;
            if (!Int32.TryParse(httpPortText, out httpPort) || !Int32.TryParse(httpsPortText, out httpsPort) ||
                httpPort < 1 || httpPort > 65535 || httpsPort < 1 || httpsPort > 65535 || httpPort == httpsPort)
            {
                MessageBox.Show("أدخل منفذين مختلفين بين 1 و65535.", "المنافذ غير صالحة",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var scriptPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Install-ServerTask.ps1");
            if (!File.Exists(scriptPath))
            {
                MessageBox.Show("ملف إعداد الخادم غير موجود: " + scriptPath, "إدارة الخادم",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            var root = FindProjectRoot();
            if (root == null)
            {
                MessageBox.Show("تعذر العثور على مجلد المشروع الذي يحتوي ملفات الخادم.",
                    "إدارة الخادم", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            var pfxPath = Path.Combine(root, "server", "certs", "server.pfx");
            var dataDefault = Environment.GetEnvironmentVariable("AQLI_DATA");
            if (String.IsNullOrWhiteSpace(dataDefault))
                dataDefault = Path.Combine(root, "server", "data");
            try
            {
                dataDefault = Path.GetFullPath(dataDefault);
            }
            catch (Exception ex)
            {
                MessageBox.Show(_networkSettingsDialog, "مسار بيانات الخادم غير صالح: " + ex.Message,
                    "إدارة الخادم", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            var hasPfx = File.Exists(pfxPath);

            if (MessageBox.Show(this,
                "سيتحقق الإعداد من شهادة HTTPS. إذا كانت قديمة أو غير صالحة فسيعيد إصدارها، وعندها يجب تثبيت شهادة CA العامة الجديدة على الهاتف. لن يُنقل ملف PFX أو مفتاح خاص.",
                "إعداد شهادة HTTPS", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK)
                return;

            string pfxPassword;
            string dataPath;
            string adminPassword;
            using (var setupDialog = new ServerSetupDialog(dataDefault, !hasPfx,
                !File.Exists(Path.Combine(dataDefault, "admin.json"))))
            {
                if (setupDialog.ShowDialog(_networkSettingsDialog) != DialogResult.OK) return;
                pfxPassword = setupDialog.PfxPassword;
                dataPath = setupDialog.DataPath;
                adminPassword = setupDialog.AdminPassword;
            }
            if (!File.Exists(Path.Combine(dataPath, "admin.json")))
            {
                if (String.IsNullOrWhiteSpace(adminPassword))
                {
                    adminPassword = PromptPassword("اختر كلمة مرور لوحة الإدارة", 8);
                    if (adminPassword == null) return;
                }
                if (adminPassword.Length < 8)
                {
                    MessageBox.Show(_networkSettingsDialog, "كلمة مرور لوحة الإدارة يجب أن تتكون من 8 أحرف على الأقل.",
                        "كلمة مرور غير صالحة", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }
            else
            {
                adminPassword = null;
            }

            try
            {
                var settingsPath = SettingsFilePath("server-dns-name.txt");
                Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
                File.WriteAllText(settingsPath, dnsName);
                File.WriteAllText(SettingsFilePath("http-port.txt"), httpPort.ToString());
                File.WriteAllText(SettingsFilePath("https-port.txt"), httpsPort.ToString());

                var input = new Dictionary<string, object>
                {
                    { "pfxPassword", pfxPassword },
                    { "dataPath", dataPath },
                    { "adminPassword", adminPassword },
                    { "confirmReissue", true }
                };
                pfxPassword = null;
                adminPassword = null;
                var inputJson = Convert.ToBase64String(Encoding.UTF8.GetBytes(_json.Serialize(input)));
                input["pfxPassword"] = null;
                input["adminPassword"] = null;

                var processInfo = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + scriptPath +
                        "\" -FromApp -ServerAddress \"" + address + "\" -AdapterMac \"" +
                        _serverMacAddress.Text.Trim() + "\" -DnsName \"" + dnsName +
                        "\" -HttpPort " + httpPort + " -HttpsPort " + httpsPort,
                    WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                _loginStatus.Text = "جارٍ إعداد الخادم وإصدار شهادة HTTPS...";
                if (_networkSettingsDialog != null) _networkSettingsDialog.UseWaitCursor = true;
                string output;
                string error;
                using (var process = new Process { StartInfo = processInfo })
                {
                    process.Start();
                    var outputTask = process.StandardOutput.ReadToEndAsync();
                    var errorTask = process.StandardError.ReadToEndAsync();
                    process.StandardInput.WriteLine(inputJson);
                    process.StandardInput.Close();
                    inputJson = null;
                    await Task.Run(() => process.WaitForExit());
                    output = await outputTask;
                    error = await errorTask;
                    if (process.ExitCode != 0)
                    {
                        var details = String.IsNullOrWhiteSpace(error) ? output : error;
                        throw new InvalidOperationException(String.IsNullOrWhiteSpace(details)
                            ? "فشل إعداد الخادم دون إرجاع تفاصيل."
                            : details.Trim());
                    }
                }
                _loginStatus.Text = "اكتمل إعداد الخادم.";
                var setupDetails = String.IsNullOrWhiteSpace(output) ? "" : output.Trim() + "\r\n\r\n";
                if (!String.IsNullOrWhiteSpace(error)) setupDetails += error.Trim() + "\r\n\r\n";
                MessageBox.Show(_networkSettingsDialog,
                    setupDetails + "اكتمل إعداد الخادم.\r\nHTTPS: https://" + address + ":" + httpsPort +
                    "\r\nشهادة CA العامة للهاتف: " + Path.Combine(root, "server", "certs", "aqli-ca.cer") +
                    "\r\nانقل ملف .cer فقط، وثبّته على الهاتف كـ CA.",
                    "اكتمل الإعداد", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                _loginStatus.Text = "تعذر إعداد الخادم.";
                MessageBox.Show(_networkSettingsDialog, ex.Message, "تعذر إعداد الخادم",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (_networkSettingsDialog != null) _networkSettingsDialog.UseWaitCursor = false;
            }
        }

        private static string FindProjectRoot()
        {
            var candidate = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (candidate != null && !File.Exists(Path.Combine(candidate.FullName, "server", "server.js")))
                candidate = candidate.Parent;
            return candidate == null ? null : candidate.FullName;
        }

        private async Task LoginAsync()
        {
            Uri uri;
            if (!Uri.TryCreate(_serverUrl.Text.Trim(), UriKind.Absolute, out uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                _loginStatus.Text = "أدخل عنوان خادم صحيحاً، مثل http://127.0.0.1:8081";
                return;
            }

            try
            {
                if (_http != null) _http.Dispose();
                _http = new HttpClient { BaseAddress = new Uri(uri.GetLeftPart(UriPartial.Authority)), Timeout = TimeSpan.FromMinutes(3) };
                var response = await ApiAsync("/admin/api/login", HttpMethod.Post, new Dictionary<string, object> { { "password", _password.Text } }, false);
                var token = StringValue(response, "token");
                if (String.IsNullOrEmpty(token)) throw new InvalidOperationException("لم يُرجع الخادم رمز دخول.");
                _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
                _password.Clear();
                if (_networkSettingsDialog != null) _networkSettingsDialog.Hide();
                ShowManagement();
                await RefreshAllAsync();
            }
            catch (Exception ex)
            {
                _loginStatus.Text = ex.Message;
            }
        }

        private void ShowManagement()
        {
            Controls.Clear();
            var page = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, Padding = new Padding(12) };
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var header = new Panel { Dock = DockStyle.Fill };
            var title = new Label
            {
                Text = "عقلي الثاني  |  مركز إدارة المؤسسة",
                Dock = DockStyle.Right,
                Width = 480,
                TextAlign = ContentAlignment.MiddleRight,
                Font = new Font(Font.FontFamily, 16F, FontStyle.Bold)
            };
            var url = new Label { Text = _http.BaseAddress.ToString(), Dock = DockStyle.Left, Width = 280, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.DimGray };
            var logout = new Button { Text = "خروج", Dock = DockStyle.Left, Width = 82 };
            logout.Click += (s, e) =>
            {
                _http.Dispose();
                _http = null;
                if (_networkSettingsDialog != null)
                {
                    _networkSettingsDialog.Dispose();
                    _networkSettingsDialog = null;
                }
                Controls.Clear();
                BuildLogin();
            };
            header.Controls.Add(title);
            header.Controls.Add(url);
            header.Controls.Add(logout);
            var tabs = new TabControl { Dock = DockStyle.Fill };
            tabs.TabPages.Add(BuildOverviewTab());
            tabs.TabPages.Add(BuildStructureTab());
            tabs.TabPages.Add(BuildAccountsTab());
            tabs.TabPages.Add(BuildBackupTab());
            tabs.TabPages.Add(BuildUpdatesTab());
            page.Controls.Add(header, 0, 0);
            page.Controls.Add(tabs, 0, 1);
            Controls.Add(page);
        }

        private TabPage BuildOverviewTab()
        {
            var tab = new TabPage("الخادم");
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new Padding(20) };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            var intro = new Label
            {
                Text = "حالة خادم المؤسسة وعناوين الاتصال للأجهزة. أبقِ الخادم ونسخه الاحتياطية قيد التشغيل.",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight
            };
            _serverSummary = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.TopRight, Font = new Font(Font.FontFamily, 12F) };
            var refresh = new Button { Text = "تحديث الحالة", Dock = DockStyle.Right, Width = 130 };
            refresh.Click += async (s, e) => await LoadStatusAsync();
            var row = new Panel { Dock = DockStyle.Fill };
            row.Controls.Add(refresh);
            layout.Controls.Add(intro, 0, 0);
            layout.Controls.Add(_serverSummary, 0, 1);
            layout.Controls.Add(row, 0, 2);
            tab.Controls.Add(layout);
            return tab;
        }

        private TabPage BuildStructureTab()
        {
            var tab = new TabPage("هيكل المؤسسة");
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Padding = new Padding(12) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 68));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
            _structureTree = new TreeView { Dock = DockStyle.Fill, HideSelection = false, RightToLeft = RightToLeft.Yes, RightToLeftLayout = true };
            var help = new Label
            {
                Text = "تظهر الفروع التنظيمية والكرات المخصصة هنا. حدّد كرة لإعادة تسميتها أو إضافة فرع تحتها. لا يمكن حذف كرة الجذر أو كرة لها فروع.",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.TopRight
            };
            layout.Controls.Add(_structureTree, 0, 0);
            layout.Controls.Add(help, 1, 0);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
            var add = new Button { Text = "إضافة فرع", Width = 120 };
            add.Click += (s, e) => AddChildNode();
            var custom = new Button { Text = "إضافة كرة مخصصة", Width = 155 };
            custom.Click += (s, e) => AddCustomNode();
            var rename = new Button { Text = "تغيير الاسم", Width = 120 };
            rename.Click += (s, e) => RenameNode();
            var remove = new Button { Text = "حذف الكرة", Width = 110 };
            remove.Click += (s, e) => RemoveNode();
            var reload = new Button { Text = "إعادة تحميل", Width = 110 };
            reload.Click += async (s, e) => await LoadStructureAsync();
            var save = new Button { Text = "حفظ إلى الخادم", Width = 150 };
            save.Click += async (s, e) => await SaveStructureAsync();
            actions.Controls.Add(add);
            actions.Controls.Add(custom);
            actions.Controls.Add(rename);
            actions.Controls.Add(remove);
            actions.Controls.Add(reload);
            actions.Controls.Add(save);
            layout.Controls.Add(actions, 0, 1);
            layout.SetColumnSpan(actions, 2);
            var outer = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
            outer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            outer.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            outer.Controls.Add(layout, 0, 0);
            _structureStatus = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, ForeColor = Color.DarkSlateBlue };
            outer.Controls.Add(_structureStatus, 0, 1);
            tab.Controls.Add(outer);
            return tab;
        }

        private TabPage BuildAccountsTab()
        {
            var tab = new TabPage("الحسابات");
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new Padding(12) };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 150));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            var editor = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 3 };
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            _accountUsername = new TextBox { Dock = DockStyle.Fill, TextAlign = HorizontalAlignment.Left };
            _accountName = new TextBox { Dock = DockStyle.Fill };
            _accountNode = new TextBox { Dock = DockStyle.Fill };
            _accountRole = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
            _accountRole.Items.AddRange(new object[] { "manager", "head", "assistant", "member" });
            _accountRole.SelectedIndex = 3;
            AddField(editor, "اسم المستخدم", _accountUsername, 0, 0);
            AddField(editor, "الاسم الظاهر", _accountName, 1, 0);
            AddField(editor, "الكرة / الفرع", _accountNode, 2, 0);
            AddField(editor, "الدور", _accountRole, 3, 0);
            var create = new Button { Text = "إنشاء حساب ورمز تفعيل", Dock = DockStyle.Fill };
            create.Click += async (s, e) => await CreateAccountAsync();
            var update = new Button { Text = "حفظ دور الحساب المحدد", Dock = DockStyle.Fill };
            update.Click += async (s, e) => await UpdateAccountAsync();
            var refresh = new Button { Text = "تحديث القائمة", Dock = DockStyle.Fill };
            refresh.Click += async (s, e) => await LoadUsersAsync();
            editor.Controls.Add(create, 0, 2);
            editor.Controls.Add(update, 1, 2);
            editor.Controls.Add(refresh, 2, 2);
            editor.SetColumnSpan(refresh, 2);
            _usersGrid = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                RightToLeft = RightToLeft.Yes
            };
            _usersGrid.Columns.Add("username", "اسم المستخدم");
            _usersGrid.Columns.Add("name", "الاسم");
            _usersGrid.Columns.Add("role", "الدور");
            _usersGrid.Columns.Add("node", "الفرع");
            _usersGrid.Columns.Add("state", "الحالة");
            _usersGrid.Columns.Add(new DataGridViewButtonColumn { Name = "toggle", HeaderText = "الإجراء", Text = "تفعيل / تعطيل", UseColumnTextForButtonValue = false });
            _usersGrid.SelectionChanged += (s, e) => SelectAccount();
            _usersGrid.CellContentClick += async (s, e) => { if (e.RowIndex >= 0 && _usersGrid.Columns[e.ColumnIndex].Name == "toggle") await ToggleAccountAsync(e.RowIndex); };
            layout.Controls.Add(editor, 0, 0);
            layout.Controls.Add(_usersGrid, 0, 1);
            _accountStatus = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight };
            layout.Controls.Add(_accountStatus, 0, 2);
            tab.Controls.Add(layout);
            return tab;
        }

        private TabPage BuildBackupTab()
        {
            var tab = new TabPage("النسخ الاحتياطي");
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new Padding(20) };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            var info = new Label { Text = "إنشاء نسخة احتياطية لبيانات خادم المؤسسة وعرض النسخ السابقة.", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight };
            _backupList = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, TextAlign = HorizontalAlignment.Left };
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            var backup = new Button { Text = "نسخ الآن", Width = 120 };
            backup.Click += async (s, e) => await CreateBackupAsync();
            var refresh = new Button { Text = "تحديث القائمة", Width = 130 };
            refresh.Click += async (s, e) => await LoadBackupsAsync();
            actions.Controls.Add(backup);
            actions.Controls.Add(refresh);
            layout.Controls.Add(info, 0, 0);
            layout.Controls.Add(_backupList, 0, 1);
            layout.Controls.Add(actions, 0, 2);
            var outer = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
            outer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            outer.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            outer.Controls.Add(layout, 0, 0);
            _backupStatus = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight };
            outer.Controls.Add(_backupStatus, 0, 1);
            tab.Controls.Add(outer);
            return tab;
        }

        private TabPage BuildUpdatesTab()
        {
            var tab = new TabPage("تحديثات التطبيق");
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 4, ColumnCount = 1, Padding = new Padding(20) };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var info = new Label
            {
                Text = "التحديث يغيّر ملفات التطبيق على خادم GitHub المحلي فقط، ثم يعيد تشغيل الخدمة. اختر dev للتجربة أولاً.",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight
            };
            var controls = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            _updateBranch = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
            _updateBranch.Items.AddRange(new object[] { "dev", "main" });
            _updateBranch.SelectedIndex = 0;
            _updateConfirmation = new TextBox { Width = 220, TextAlign = HorizontalAlignment.Left };
            var update = new Button { Text = "تحديث الفرع", Width = 130 };
            update.Click += async (s, e) => await UpdateBranchAsync();
            var refresh = new Button { Text = "فحص التحديثات", Width = 130 };
            refresh.Click += async (s, e) => await LoadUpdatesAsync();
            controls.Controls.Add(_updateBranch);
            controls.Controls.Add(_updateConfirmation);
            controls.Controls.Add(update);
            controls.Controls.Add(refresh);
            var rollback = new Button { Text = "الرجوع إلى النسخة السابقة", Dock = DockStyle.Right, Width = 200 };
            rollback.Click += async (s, e) => await RollbackAsync();
            var actions = new Panel { Dock = DockStyle.Fill };
            actions.Controls.Add(rollback);
            _updateStatus = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.TopRight };
            layout.Controls.Add(info, 0, 0);
            layout.Controls.Add(controls, 0, 1);
            layout.Controls.Add(actions, 0, 2);
            layout.Controls.Add(_updateStatus, 0, 3);
            tab.Controls.Add(layout);
            return tab;
        }

        private static void AddField(TableLayoutPanel panel, string caption, Control input, int column, int row)
        {
            var stack = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
            stack.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            stack.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            stack.Controls.Add(new Label { Text = caption, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight }, 0, 0);
            stack.Controls.Add(input, 0, 1);
            panel.Controls.Add(stack, column, row);
        }

        private async Task RefreshAllAsync()
        {
            await LoadStatusAsync();
            await LoadStructureAsync();
            await LoadUsersAsync();
            await LoadBackupsAsync();
            await LoadUpdatesAsync();
        }

        private async Task LoadStatusAsync()
        {
            try
            {
                var status = await ApiAsync("/admin/api/status", HttpMethod.Get, null, true);
                var protocol = StringValue(status, "protocol");
                var port = StringValue(status, "port");
                var httpsPort = StringValue(status, "httpsPort");
                var dnsName = StringValue(status, "dnsName");
                var ips = Join(ReadList(status, "ips"));
                var clientPort = String.IsNullOrEmpty(httpsPort) ? port : httpsPort;
                var clientHost = String.IsNullOrEmpty(dnsName) ? "<عنوان-الخادم>" : dnsName;
                _serverSummary.Text =
                    "الخدمة: " + StringValue(status, "name") + Environment.NewLine +
                    "الفرع: " + StringValue(status, "branch") + "    الإصدار: " + StringValue(status, "version") + "    الالتزام: " + StringValue(status, "commit") + Environment.NewLine +
                    "عناوين الشبكة: " + (String.IsNullOrEmpty(ips) ? "لا يوجد عنوان متاح" : ips) + Environment.NewLine +
                    "اسم DNS الداخلي: " + (String.IsNullOrEmpty(dnsName) ? "غير مضبوط" : dnsName) + Environment.NewLine +
                    "منفذ الإدارة المحلي: " + port + "    منفذ HTTPS للأجهزة: " + (String.IsNullOrEmpty(httpsPort) ? "غير مفعّل" : httpsPort) +
                    "    مدة التشغيل: " + StringValue(status, "uptimeMin") + " دقيقة" + Environment.NewLine +
                    "الحسابات: " + StringValue(status, "users") + "    المهام: " + StringValue(status, "tasks") + Environment.NewLine +
                    "مجلد البيانات: " + StringValue(status, "dataDir") + Environment.NewLine +
                    "رابط الاتصال للأجهزة: " + protocol + "://" + clientHost + ":" + clientPort;
            }
            catch (Exception ex) { if (_serverSummary != null) _serverSummary.Text = ex.Message; }
        }

        private async Task LoadStructureAsync()
        {
            try
            {
                var result = await ApiAsync("/admin/api/structure", HttpMethod.Get, null, true);
                _structure = Map(result, "structure");
                if (_structure == null)
                {
                    _structure = NewStructure();
                    _expectedStructureVersion = 0;
                }
                else _expectedStructureVersion = Number(_structure, "savedAt");
                RenderStructure();
                _structureStatus.Text = _expectedStructureVersion == 0 ? "هيكل جديد غير محفوظ." : "آخر حفظ: " + DateTimeOffset.FromUnixTimeMilliseconds(_expectedStructureVersion).ToLocalTime().ToString("g");
            }
            catch (Exception ex) { _structureStatus.Text = ex.Message; }
        }

        private static Dictionary<string, object> NewStructure()
        {
            return new Dictionary<string, object>
            {
                { "nodes", new List<object> { new Dictionary<string, object> { { "id", "root" }, { "type", "dept" }, { "name", "المؤسسة" }, { "parent", null } } } },
                { "people", new Dictionary<string, object>() }
            };
        }

        private void RenderStructure()
        {
            _structureTree.BeginUpdate();
            _structureTree.Nodes.Clear();
            var nodes = Maps(_structure, "nodes");
            var root = nodes.Find(delegate(Dictionary<string, object> n) { return StringValue(n, "id") == "root"; });
            if (root == null) { _structureTree.EndUpdate(); return; }
            var rootTree = MakeTreeNode(root);
            _structureTree.Nodes.Add(rootTree);
            var added = new HashSet<string> { "root" };
            bool progress = true;
            while (progress)
            {
                progress = false;
                foreach (var node in nodes)
                {
                    var id = StringValue(node, "id");
                    if (added.Contains(id)) continue;
                    var parentId = StringValue(node, "parent");
                    if (String.IsNullOrEmpty(parentId) && StringValue(node, "type") == "custom")
                    {
                        var links = ReadList(node, "links");
                        if (links.Count > 0) parentId = Convert.ToString(links[0]);
                    }
                    var parent = FindTreeNode(rootTree, parentId);
                    if (parent == null) continue;
                    parent.Nodes.Add(MakeTreeNode(node));
                    added.Add(id);
                    progress = true;
                }
            }
            _structureTree.ExpandAll();
            _structureTree.SelectedNode = rootTree;
            _structureTree.EndUpdate();
        }

        private TreeNode MakeTreeNode(Dictionary<string, object> node)
        {
            var label = NodeType(StringValue(node, "type")) + " · " + StringValue(node, "name");
            return new TreeNode(label) { Tag = node };
        }

        private static TreeNode FindTreeNode(TreeNode root, string id)
        {
            if (root == null) return null;
            var node = root.Tag as Dictionary<string, object>;
            if (node != null && StringValue(node, "id") == id) return root;
            foreach (TreeNode child in root.Nodes)
            {
                var found = FindTreeNode(child, id);
                if (found != null) return found;
            }
            return null;
        }

        private static string NodeType(string type)
        {
            switch (type)
            {
                case "dept": return "قسم";
                case "division": return "شعبة";
                case "unit": return "وحدة";
                case "section": return "قسم وحدة";
                case "personnel": return "الذاتية";
                case "employee": return "موظف";
                case "custom": return "كرة مخصصة";
                default: return type;
            }
        }

        private void AddChildNode()
        {
            var selected = SelectedNode();
            if (selected == null) return;
            var childType = ChildType(StringValue(selected, "type"));
            if (String.IsNullOrEmpty(childType)) { _structureStatus.Text = "لا يمكن إضافة فرع تحت هذه الكرة."; return; }
            var name = Prompt("اسم " + NodeType(childType), "");
            if (String.IsNullOrWhiteSpace(name)) return;
            var id = Guid.NewGuid().ToString("N").Substring(0, 12);
            Maps(_structure, "nodes").Add(new Dictionary<string, object>
            {
                { "id", id }, { "type", childType }, { "name", name.Trim() }, { "parent", StringValue(selected, "id") }
            });
            RenderStructure();
            SelectNode(id);
            _structureStatus.Text = "أضف الفرع محلياً؛ اضغط «حفظ إلى الخادم» لاعتماده.";
        }

        private void AddCustomNode()
        {
            var selected = SelectedNode();
            if (selected == null) return;
            var name = Prompt("اسم الكرة المخصصة", "");
            if (String.IsNullOrWhiteSpace(name)) return;
            var id = Guid.NewGuid().ToString("N").Substring(0, 12);
            Maps(_structure, "nodes").Add(new Dictionary<string, object>
            {
                { "id", id }, { "type", "custom" }, { "name", name.Trim() }, { "parent", null },
                { "color", "#c084fc" }, { "links", new List<object> { StringValue(selected, "id") } }
            });
            RenderStructure();
            SelectNode(id);
            _structureStatus.Text = "أضيفت الكرة المخصصة محلياً؛ احفظ الهيكل لاعتمادها.";
        }

        private void RenameNode()
        {
            var selected = SelectedNode();
            if (selected == null) return;
            var name = Prompt("تغيير اسم الكرة", StringValue(selected, "name"));
            if (String.IsNullOrWhiteSpace(name)) return;
            selected["name"] = name.Trim();
            var id = StringValue(selected, "id");
            RenderStructure();
            SelectNode(id);
            _structureStatus.Text = "تغيّر الاسم محلياً؛ احفظ الهيكل لاعتماده.";
        }

        private void RemoveNode()
        {
            var selected = SelectedNode();
            if (selected == null || StringValue(selected, "id") == "root") { _structureStatus.Text = "لا يمكن حذف كرة الجذر."; return; }
            var id = StringValue(selected, "id");
            var nodes = Maps(_structure, "nodes");
            if (nodes.Exists(delegate(Dictionary<string, object> n) { return StringValue(n, "parent") == id; }))
            {
                _structureStatus.Text = "انقل أو احذف الفروع التابعة أولاً.";
                return;
            }
            if (MessageBox.Show(this, "حذف الكرة المحددة من الهيكل؟", "تأكيد الحذف", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            nodes.Remove(selected);
            foreach (var node in nodes)
            {
                var links = ReadList(node, "links");
                if (links.Contains(id)) node["links"] = new List<object>(links.FindAll(delegate(object link) { return Convert.ToString(link) != id; }));
            }
            var people = Map(_structure, "people");
            foreach (var person in people.Values)
            {
                var record = person as Dictionary<string, object>;
                if (record == null) continue;
                var places = ReadList(record, "places");
                record["places"] = new List<object>(places.FindAll(delegate(object place)
                {
                    var location = place as Dictionary<string, object>;
                    return location == null || StringValue(location, "node") != id;
                }));
            }
            RenderStructure();
            _structureStatus.Text = "حُذفت الكرة محلياً؛ احفظ الهيكل لاعتماد الحذف.";
        }

        private async Task SaveStructureAsync()
        {
            try
            {
                var result = await ApiAsync("/admin/api/structure", HttpMethod.Put, new Dictionary<string, object>
                {
                    { "expectedSavedAt", _expectedStructureVersion }, { "structure", _structure }
                }, true);
                _expectedStructureVersion = Number(result, "savedAt");
                _structureStatus.Text = "تم حفظ الهيكل على خادم المؤسسة.";
            }
            catch (Exception ex) { _structureStatus.Text = ex.Message; }
        }

        private Dictionary<string, object> SelectedNode()
        {
            return _structureTree.SelectedNode == null ? null : _structureTree.SelectedNode.Tag as Dictionary<string, object>;
        }

        private void SelectNode(string id)
        {
            foreach (TreeNode root in _structureTree.Nodes)
            {
                var node = FindTreeNode(root, id);
                if (node != null) { _structureTree.SelectedNode = node; return; }
            }
        }

        private static string ChildType(string parent)
        {
            switch (parent)
            {
                case "dept": return "division";
                case "division": return "unit";
                case "unit": return "section";
                default: return null;
            }
        }

        private async Task LoadUsersAsync()
        {
            try
            {
                var result = await ApiAsync("/admin/api/users", HttpMethod.Get, null, true);
                _usersGrid.Rows.Clear();
                foreach (var item in ReadList(result, "users"))
                {
                    var user = item as Dictionary<string, object>;
                    if (user == null) continue;
                    var state = Truth(user, "disabled") ? "معطّل" : Truth(user, "active") ? "مفعّل" : Truth(user, "pendingInvite") ? "بانتظار التفعيل" : "غير مفعّل";
                    var row = _usersGrid.Rows.Add(StringValue(user, "username"), StringValue(user, "name"), NodeType(StringValue(user, "role")), StringValue(user, "node"), state,
                        Truth(user, "disabled") ? "تفعيل" : "تعطيل");
                    _usersGrid.Rows[row].Tag = user;
                }
                _accountStatus.Text = "تم تحميل الحسابات.";
            }
            catch (Exception ex) { _accountStatus.Text = ex.Message; }
        }

        private void SelectAccount()
        {
            if (_usersGrid.CurrentRow == null) return;
            var user = _usersGrid.CurrentRow.Tag as Dictionary<string, object>;
            if (user == null) return;
            _accountUsername.Text = StringValue(user, "username");
            _accountName.Text = StringValue(user, "name");
            _accountNode.Text = StringValue(user, "node");
            var role = StringValue(user, "role");
            _accountRole.SelectedItem = role;
            if (_accountRole.SelectedIndex < 0) _accountRole.SelectedIndex = 3;
        }

        private async Task CreateAccountAsync()
        {
            if (String.IsNullOrWhiteSpace(_accountUsername.Text)) { _accountStatus.Text = "اكتب اسم المستخدم."; return; }
            try
            {
                var result = await ApiAsync("/admin/api/users", HttpMethod.Post, new Dictionary<string, object>
                {
                    { "username", _accountUsername.Text.Trim() },
                    { "name", _accountName.Text.Trim() },
                    { "node", _accountNode.Text.Trim() },
                    { "role", Convert.ToString(_accountRole.SelectedItem ?? "member") }
                }, true);
                MessageBox.Show(this, "اسم المستخدم: " + StringValue(result, "username") + Environment.NewLine +
                    "رمز التفعيل (يظهر مرة واحدة): " + StringValue(result, "code") + Environment.NewLine +
                    "صالح لمدة ٤٨ ساعة.", "حساب جديد", MessageBoxButtons.OK, MessageBoxIcon.Information);
                await LoadUsersAsync();
            }
            catch (Exception ex) { _accountStatus.Text = ex.Message; }
        }

        private async Task UpdateAccountAsync()
        {
            if (_usersGrid.CurrentRow == null) { _accountStatus.Text = "اختر حساباً من القائمة أولاً."; return; }
            try
            {
                await ApiAsync("/admin/api/users/role", HttpMethod.Post, new Dictionary<string, object>
                {
                    { "username", _accountUsername.Text.Trim() },
                    { "role", Convert.ToString(_accountRole.SelectedItem ?? "member") },
                    { "node", _accountNode.Text.Trim() }
                }, true);
                await LoadUsersAsync();
                _accountStatus.Text = "تم تحديث دور الحساب وفرعه.";
            }
            catch (Exception ex) { _accountStatus.Text = ex.Message; }
        }

        private async Task ToggleAccountAsync(int rowIndex)
        {
            var user = _usersGrid.Rows[rowIndex].Tag as Dictionary<string, object>;
            if (user == null) return;
            var disabled = !Truth(user, "disabled");
            try
            {
                await ApiAsync("/admin/api/users/disable", HttpMethod.Post, new Dictionary<string, object>
                {
                    { "username", StringValue(user, "username") }, { "disabled", disabled }
                }, true);
                await LoadUsersAsync();
            }
            catch (Exception ex) { _accountStatus.Text = ex.Message; }
        }

        private async Task LoadBackupsAsync()
        {
            try
            {
                var result = await ApiAsync("/admin/api/backups", HttpMethod.Get, null, true);
                _backupList.Text = "مجلد النسخ: " + StringValue(result, "dest") + Environment.NewLine + Environment.NewLine +
                    (ReadList(result, "list").Count == 0 ? "لا توجد نسخ سابقة." : Join(ReadList(result, "list")));
                _backupStatus.Text = "تم تحديث قائمة النسخ.";
            }
            catch (Exception ex) { _backupStatus.Text = ex.Message; }
        }

        private async Task CreateBackupAsync()
        {
            try
            {
                var result = await ApiAsync("/admin/api/backup", HttpMethod.Post, new Dictionary<string, object>(), true);
                _backupStatus.Text = StringValue(result, "message");
                await LoadBackupsAsync();
            }
            catch (Exception ex) { _backupStatus.Text = ex.Message; }
        }

        private async Task LoadUpdatesAsync()
        {
            try
            {
                var result = await ApiAsync("/admin/api/updates", HttpMethod.Get, null, true);
                _updateStatus.Text = "الفرع الحالي: " + StringValue(result, "branch") + Environment.NewLine +
                    "الالتزام: " + StringValue(result, "commit") + "    تحديثات متاحة: " + StringValue(result, "behind") + Environment.NewLine +
                    "تعديلات محلية غير مرفوعة: " + (Truth(result, "dirty") ? "نعم - التحديث متوقف لحماية الملفات" : "لا") + Environment.NewLine +
                    "آخر تحديث: " + StringValue(Map(result, "lastUpdate"), "branch");
            }
            catch (Exception ex) { _updateStatus.Text = ex.Message; }
        }

        private async Task UpdateBranchAsync()
        {
            var branch = Convert.ToString(_updateBranch.SelectedItem ?? "dev");
            if (_updateConfirmation.Text.Trim() != branch)
            {
                _updateStatus.Text = "اكتب اسم الفرع " + branch + " حرفياً للتأكيد.";
                return;
            }
            if (MessageBox.Show(this, "سيُحدَّث خادم المؤسسة إلى الفرع " + branch + " بعد النسخ الاحتياطي، وقد تتوقف الخدمة مؤقتاً. هل تتابع؟",
                "تأكيد تحديث الخادم", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            try
            {
                var result = await ApiAsync("/admin/api/update", HttpMethod.Post, new Dictionary<string, object>
                {
                    { "branch", branch }, { "confirm", branch }
                }, true);
                _updateStatus.Text = "تم التحديث من " + StringValue(result, "from") + " إلى " + StringValue(result, "to") +
                    ". الخدمة ستُعاد تشغيلها. النسخة الاحتياطية: " + StringValue(result, "backup");
            }
            catch (Exception ex) { _updateStatus.Text = ex.Message; }
        }

        private async Task RollbackAsync()
        {
            if (MessageBox.Show(this, "الرجوع إلى نسخة الخادم السابقة؟", "تأكيد الرجوع", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            try
            {
                var result = await ApiAsync("/admin/api/rollback", HttpMethod.Post, new Dictionary<string, object>(), true);
                _updateStatus.Text = "تم الرجوع إلى " + StringValue(result, "restoredTo") + ". الخدمة ستُعاد تشغيلها.";
            }
            catch (Exception ex) { _updateStatus.Text = ex.Message; }
        }

        private async Task<Dictionary<string, object>> ApiAsync(string path, HttpMethod method, object body, bool authenticated)
        {
            var request = new HttpRequestMessage(method, path);
            if (body != null) request.Content = new StringContent(_json.Serialize(body), Encoding.UTF8, "application/json");
            using (request)
            using (var response = await _http.SendAsync(request))
            {
                var text = await response.Content.ReadAsStringAsync();
                Dictionary<string, object> data;
                try { data = _json.Deserialize<Dictionary<string, object>>(text); }
                catch { data = new Dictionary<string, object>(); }
                if (!response.IsSuccessStatusCode)
                {
                    if (authenticated && response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                        throw new InvalidOperationException("انتهت جلسة الإدارة. أغلق التطبيق وسجّل الدخول من جديد.");
                    var message = StringValue(data, "error");
                    if (String.IsNullOrEmpty(message)) message = "فشل الطلب (" + (int)response.StatusCode + ").";
                    throw new InvalidOperationException(message);
                }
                return data ?? new Dictionary<string, object>();
            }
        }

        private static string Prompt(string caption, string initial)
        {
            using (var dialog = new Form())
            using (var input = new TextBox())
            using (var ok = new Button())
            using (var cancel = new Button())
            {
                dialog.Text = caption;
                dialog.Size = new Size(420, 150);
                dialog.StartPosition = FormStartPosition.CenterParent;
                dialog.RightToLeft = RightToLeft.Yes;
                dialog.RightToLeftLayout = true;
                input.Text = initial;
                input.Dock = DockStyle.Top;
                ok.Text = "موافق";
                ok.DialogResult = DialogResult.OK;
                cancel.Text = "إلغاء";
                cancel.DialogResult = DialogResult.Cancel;
                var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 42 };
                buttons.Controls.Add(ok);
                buttons.Controls.Add(cancel);
                dialog.Controls.Add(input);
                dialog.Controls.Add(buttons);
                dialog.AcceptButton = ok;
                dialog.CancelButton = cancel;
                return dialog.ShowDialog() == DialogResult.OK ? input.Text : null;
            }
        }

        private static Dictionary<string, object> Map(Dictionary<string, object> source, string key)
        {
            if (source == null || !source.ContainsKey(key)) return null;
            return source[key] as Dictionary<string, object>;
        }

        private static List<Dictionary<string, object>> Maps(Dictionary<string, object> source, string key)
        {
            var output = new List<Dictionary<string, object>>();
            foreach (var item in ReadList(source, key))
            {
                var map = item as Dictionary<string, object>;
                if (map != null) output.Add(map);
            }
            return output;
        }

        private static List<object> ReadList(Dictionary<string, object> source, string key)
        {
            var output = new List<object>();
            if (source == null || !source.ContainsKey(key)) return output;
            var list = source[key] as IEnumerable;
            if (list == null || source[key] is string) return output;
            foreach (var item in list) output.Add(item);
            return output;
        }

        private static string StringValue(Dictionary<string, object> source, string key)
        {
            if (source == null || !source.ContainsKey(key) || source[key] == null) return "";
            return Convert.ToString(source[key]);
        }

        private static long Number(Dictionary<string, object> source, string key)
        {
            long value;
            return source != null && source.ContainsKey(key) && Int64.TryParse(Convert.ToString(source[key]), out value) ? value : 0;
        }

        private static bool Truth(Dictionary<string, object> source, string key)
        {
            return source != null && source.ContainsKey(key) && source[key] is bool && (bool)source[key];
        }

        private static string Join(List<object> values)
        {
            var output = new List<string>();
            foreach (var value in values) output.Add(Convert.ToString(value));
            return String.Join(Environment.NewLine, output.ToArray());
        }
    }
}
