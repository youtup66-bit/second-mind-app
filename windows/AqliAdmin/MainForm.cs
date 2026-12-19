using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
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
        private Control _launcherPage;
        private FlowLayoutPanel _launcherIcons;
        private ComboBox _networkAdapter;
        private ComboBox _ipAssignmentMode;
        private Label _networkDetails;
        private Label _networkApplyStatus;
        private TextBox _serverAddress;
        private TextBox _serverMacAddress;
        private TextBox _serverDnsName;
        private TextBox _staticIpAddress;
        private TextBox _staticSubnetMask;
        private TextBox _staticGateway;
        private TextBox _staticDnsServers;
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
        private Button _firebaseLinkButton;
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
        private int _selectedAdapterIndex = -1;

        private static readonly Color UiBg = Color.FromArgb(11, 17, 32);
        private static readonly Color UiSurface = Color.FromArgb(23, 35, 59);
        private static readonly Color UiSurfaceAlt = Color.FromArgb(34, 47, 77);
        private static readonly Color UiBorder = Color.FromArgb(42, 57, 92);
        private static readonly Color UiText = Color.FromArgb(237, 241, 251);
        private static readonly Color UiAccent = Color.FromArgb(137, 120, 255);

        private static void ApplyWindowsTheme(Control root)
        {
            if (root == null) return;
            if (root is Form || root is Panel || root is TableLayoutPanel || root is FlowLayoutPanel ||
                root is TabControl || root is TabPage || root is GroupBox)
                root.BackColor = root is Form ? UiBg : UiSurface;
            root.ForeColor = UiText;

            var button = root as Button;
            if (button != null)
            {
                var primary = button.Text.IndexOf("دخول", StringComparison.Ordinal) >= 0 ||
                    button.Text.IndexOf("تطبيق", StringComparison.Ordinal) >= 0 ||
                    button.Text.IndexOf("إنشاء", StringComparison.Ordinal) >= 0 ||
                    button.Text.IndexOf("حفظ", StringComparison.Ordinal) >= 0 ||
                    button.Text.IndexOf("متابعة", StringComparison.Ordinal) >= 0 ||
                    button.Text.IndexOf("نسخ الآن", StringComparison.Ordinal) >= 0 ||
                    button.Text.IndexOf("رفع", StringComparison.Ordinal) >= 0;
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderSize = 0;
                button.UseVisualStyleBackColor = false;
                button.BackColor = primary ? UiAccent : UiSurfaceAlt;
                button.ForeColor = Color.White;
                button.Font = new Font(button.Font, FontStyle.Bold);
                button.Cursor = Cursors.Hand;
            }

            var textBox = root as TextBox;
            if (textBox != null)
            {
                textBox.BackColor = UiBg;
                textBox.ForeColor = UiText;
                textBox.BorderStyle = BorderStyle.FixedSingle;
            }
            var combo = root as ComboBox;
            if (combo != null)
            {
                combo.BackColor = UiSurfaceAlt;
                combo.ForeColor = UiText;
                combo.FlatStyle = FlatStyle.Flat;
            }
            var tree = root as TreeView;
            if (tree != null)
            {
                tree.BackColor = UiBg;
                tree.ForeColor = UiText;
                tree.LineColor = UiBorder;
            }
            var grid = root as DataGridView;
            if (grid != null)
            {
                grid.EnableHeadersVisualStyles = false;
                grid.BackgroundColor = UiBg;
                grid.GridColor = UiBorder;
                grid.BorderStyle = BorderStyle.None;
                grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
                grid.ColumnHeadersDefaultCellStyle.BackColor = UiSurfaceAlt;
                grid.ColumnHeadersDefaultCellStyle.ForeColor = UiText;
                grid.DefaultCellStyle.BackColor = UiBg;
                grid.DefaultCellStyle.ForeColor = UiText;
                grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(70, 62, 137);
                grid.DefaultCellStyle.SelectionForeColor = Color.White;
                grid.AlternatingRowsDefaultCellStyle.BackColor = UiSurface;
            }

            var label = root as Label;
            if (label != null && label.ForeColor != Color.Firebrick)
                label.ForeColor = UiText;

            foreach (Control child in root.Controls) ApplyWindowsTheme(child);
        }

        private static Bitmap CreateLauncherIcon(bool refresh)
        {
            var bitmap = new Bitmap(48, 48);
            using (var graphics = Graphics.FromImage(bitmap))
            using (var pen = new Pen(UiAccent, 2.4f))
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                if (!refresh)
                {
                    graphics.DrawEllipse(pen, 8, 8, 32, 32);
                    graphics.DrawEllipse(pen, 17, 8, 14, 32);
                    graphics.DrawArc(pen, 9, 15, 30, 18, 190, 160);
                    graphics.DrawLine(pen, 9, 24, 39, 24);
                }
                else
                {
                    graphics.DrawArc(pen, 9, 9, 30, 30, 205, 250);
                    graphics.DrawLine(pen, 10, 10, 11, 20);
                    graphics.DrawLine(pen, 10, 10, 20, 10);
                    graphics.DrawLine(pen, 38, 38, 37, 28);
                    graphics.DrawLine(pen, 38, 38, 28, 38);
                }
            }
            return bitmap;
        }

        private sealed class OrganizationStructureDialog : Form
        {
            private readonly JavaScriptSerializer _json = new JavaScriptSerializer();
            private readonly TextBox _url;
            private readonly TextBox _password;
            private readonly Label _connection;
            private readonly Label _rootSummary;
            private readonly Label _divisionHeading;
            private readonly Label _unitHeading;
            private readonly Label _memberHeading;
            private readonly FlowLayoutPanel _directNodes;
            private readonly FlowLayoutPanel _divisions;
            private readonly FlowLayoutPanel _units;
            private readonly FlowLayoutPanel _members;
            private readonly Button _connect;
            private readonly Button _refresh;
            private readonly System.Windows.Forms.Timer _timer;
            private HttpClient _client;
            private Dictionary<string, object> _structure;
            private List<Dictionary<string, object>> _accounts = new List<Dictionary<string, object>>();
            private string _selectedDivision;
            private string _selectedNode = "root";
            private long _savedAt;
            private DateTime _lastRefresh;
            private bool _busy;
            private bool _connected;

            public OrganizationStructureDialog(string serverUrl)
            {
                Text = "هيكل المؤسسة والمنتسبون";
                StartPosition = FormStartPosition.CenterParent;
                MinimumSize = new Size(980, 680);
                Size = new Size(1180, 820);
                RightToLeft = RightToLeft.Yes;
                RightToLeftLayout = true;
                Font = new Font("Segoe UI", 10F);
                BackColor = UiBg;

                var page = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 1, RowCount = 3 };
                page.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));
                page.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
                page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

                var header = new Panel { Dock = DockStyle.Fill, BackColor = UiBg };
                var title = new Label
                {
                    Text = "الهيكل التنظيمي",
                    Dock = DockStyle.Right,
                    Width = 320,
                    TextAlign = ContentAlignment.MiddleRight,
                    Font = new Font(Font.FontFamily, 20F, FontStyle.Bold),
                    ForeColor = UiText
                };
                var subtitle = new Label
                {
                    Text = "الهيكل المتزامن من تطبيق Android",
                    Dock = DockStyle.Right,
                    Width = 290,
                    TextAlign = ContentAlignment.MiddleRight,
                    ForeColor = Color.FromArgb(164, 178, 203)
                };
                header.Controls.Add(subtitle);
                header.Controls.Add(title);

                var connectRow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, BackColor = UiBg, Padding = new Padding(0, 4, 0, 0) };
                _url = new TextBox { Text = serverUrl, Width = 190, Height = 32, TextAlign = HorizontalAlignment.Left };
                _password = new TextBox { Width = 150, Height = 32, UseSystemPasswordChar = true };
                _connect = new Button { Text = "اتصال", Width = 82, Height = 34 };
                _connect.Click += async (s, e) => await ConnectAsync();
                _refresh = new Button { Text = "⟳  تحديث التزامن", Width = 145, Height = 34, Enabled = false };
                _refresh.Click += async (s, e) => await RefreshStructureAsync();
                _connection = new Label { Text = "أدخل كلمة مرور لوحة الإدارة للاتصال بالخادم", Width = 270, Height = 34, TextAlign = ContentAlignment.MiddleRight, ForeColor = Color.FromArgb(177, 190, 211), AutoEllipsis = true };
                connectRow.Controls.Add(_connection);
                connectRow.Controls.Add(_refresh);
                connectRow.Controls.Add(_connect);
                connectRow.Controls.Add(_password);
                connectRow.Controls.Add(new Label { Text = "كلمة المرور", Width = 92, Height = 34, TextAlign = ContentAlignment.MiddleRight });
                connectRow.Controls.Add(_url);
                connectRow.Controls.Add(new Label { Text = "الخادم", Width = 52, Height = 34, TextAlign = ContentAlignment.MiddleRight });

                var content = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(0, 8, 0, 0) };
                content.RowStyles.Add(new RowStyle(SizeType.Absolute, 112));
                content.RowStyles.Add(new RowStyle(SizeType.Absolute, 172));
                content.RowStyles.Add(new RowStyle(SizeType.Absolute, 155));
                content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

                _rootSummary = new Label { Dock = DockStyle.Fill, Text = "القسم الرئيسي", TextAlign = ContentAlignment.MiddleRight, Font = new Font(Font.FontFamily, 16F, FontStyle.Bold), ForeColor = UiText };
                var rootPanel = SectionPanel("القسم والمنتسبون المرتبطون به مباشرة", _rootSummary, out _directNodes);
                _divisionHeading = new Label { Dock = DockStyle.Fill, Text = "الشُعب", TextAlign = ContentAlignment.MiddleRight, Font = new Font(Font.FontFamily, 14F, FontStyle.Bold), ForeColor = UiText };
                var divisionPanel = SectionPanel("الشُعب", _divisionHeading, out _divisions);
                _unitHeading = new Label { Dock = DockStyle.Fill, Text = "الوحدات", TextAlign = ContentAlignment.MiddleRight, Font = new Font(Font.FontFamily, 14F, FontStyle.Bold), ForeColor = UiText };
                var unitPanel = SectionPanel("الوحدات والأقسام الفرعية", _unitHeading, out _units);
                _memberHeading = new Label { Dock = DockStyle.Fill, Text = "المنتسبون", TextAlign = ContentAlignment.MiddleRight, Font = new Font(Font.FontFamily, 14F, FontStyle.Bold), ForeColor = UiText };
                var memberPanel = SectionPanel("المنتسبون المرتبطون مباشرة بالاختيار", _memberHeading, out _members);
                content.Controls.Add(rootPanel, 0, 0);
                content.Controls.Add(divisionPanel, 0, 1);
                content.Controls.Add(unitPanel, 0, 2);
                content.Controls.Add(memberPanel, 0, 3);

                page.Controls.Add(header, 0, 0);
                page.Controls.Add(connectRow, 0, 1);
                page.Controls.Add(content, 0, 2);
                Controls.Add(page);
                ApplyWindowsTheme(this);
                _connection.ForeColor = Color.FromArgb(177, 190, 211);

                _timer = new System.Windows.Forms.Timer { Interval = 10000 };
                _timer.Tick += async (s, e) => { if (_connected) await RefreshStructureAsync(); };
                Disposed += (s, e) =>
                {
                    _timer.Stop();
                    _timer.Dispose();
                    if (_client != null) _client.Dispose();
                };
            }

            private static Panel SectionPanel(string heading, Label headingLabel, out FlowLayoutPanel items)
            {
                var panel = new Panel { Dock = DockStyle.Fill, BackColor = UiSurface, Padding = new Padding(12), Margin = new Padding(0, 5, 0, 5) };
                var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = UiSurface };
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
                layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                headingLabel.Text = heading;
                items = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, WrapContents = false, FlowDirection = FlowDirection.RightToLeft, BackColor = UiSurface };
                layout.Controls.Add(headingLabel, 0, 0);
                layout.Controls.Add(items, 0, 1);
                panel.Controls.Add(layout);
                return panel;
            }

            private async Task ConnectAsync()
            {
                Uri uri;
                if (!Uri.TryCreate(_url.Text.Trim(), UriKind.Absolute, out uri) ||
                    (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                {
                    SetConnection("أدخل عنوان خادم صحيحاً.", Color.OrangeRed);
                    return;
                }
                if (String.IsNullOrWhiteSpace(_password.Text))
                {
                    SetConnection("أدخل كلمة مرور لوحة الإدارة.", Color.OrangeRed);
                    return;
                }
                _busy = true;
                _connect.Enabled = false;
                SetConnection("جارٍ الاتصال بالخادم…", UiText);
                try
                {
                    if (_client != null) _client.Dispose();
                    _client = new HttpClient { BaseAddress = new Uri(uri.GetLeftPart(UriPartial.Authority) + "/"), Timeout = TimeSpan.FromSeconds(8) };
                    var payload = _json.Serialize(new Dictionary<string, object> { { "password", _password.Text } });
                    _password.Clear();
                    var response = await _client.PostAsync("admin/api/login", new StringContent(payload, Encoding.UTF8, "application/json"));
                    var result = _json.Deserialize<Dictionary<string, object>>(await response.Content.ReadAsStringAsync());
                    if (!response.IsSuccessStatusCode) throw new InvalidOperationException(StringValue(result, "error") ?? "تعذر تسجيل الدخول.");
                    var token = StringValue(result, "token");
                    if (String.IsNullOrEmpty(token)) throw new InvalidOperationException("لم يُرجع الخادم رمز دخول.");
                    _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    _connected = true;
                    _refresh.Enabled = true;
                    _password.Enabled = false;
                    _connect.Text = "متصل";
                    _busy = false;
                    await RefreshStructureAsync();
                    _timer.Start();
                }
                catch (Exception ex)
                {
                    _connected = false;
                    _refresh.Enabled = false;
                    _password.Enabled = true;
                    _connect.Enabled = true;
                    SetConnection("تعذر الاتصال: " + ex.Message, Color.FromArgb(255, 128, 128));
                }
                finally { _busy = false; }
            }

            private async Task RefreshStructureAsync()
            {
                if (!_connected || _busy || _client == null) return;
                _busy = true;
                _refresh.Enabled = false;
                try
                {
                    var structureResponse = await _client.GetAsync("admin/api/structure");
                    if (structureResponse.StatusCode == HttpStatusCode.Unauthorized)
                        throw new InvalidOperationException("انتهت جلسة الإدارة؛ أعد الاتصال.");
                    structureResponse.EnsureSuccessStatusCode();
                    var structureResult = _json.Deserialize<Dictionary<string, object>>(await structureResponse.Content.ReadAsStringAsync());
                    _structure = Map(structureResult, "structure");
                    var accountsResponse = await _client.GetAsync("admin/api/users");
                    accountsResponse.EnsureSuccessStatusCode();
                    var accountsResult = _json.Deserialize<Dictionary<string, object>>(await accountsResponse.Content.ReadAsStringAsync());
                    _accounts = Maps(accountsResult, "users");
                    _savedAt = Number(_structure, "savedAt");
                    _lastRefresh = DateTime.Now;
                    _connected = true;
                    RenderDashboard();
                    var saved = _savedAt > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(_savedAt).ToLocalTime().ToString("g") : "لم يرفع Android الهيكل بعد";
                    SetConnection("متصل • التزامن التلقائي يعمل • آخر تحديث: " + (_savedAt > 0 ? saved : "بانتظار الهيكل"), Color.FromArgb(106, 220, 174));
                }
                catch (Exception ex)
                {
                    var sessionExpired = ex.Message.Contains("انتهت جلسة") || ex.Message.Contains("401");
                    if (sessionExpired)
                    {
                        _connected = false;
                        _timer.Stop();
                        _password.Enabled = true;
                        _connect.Text = "إعادة الاتصال";
                        _connect.Enabled = true;
                    }
                    SetConnection("تعذر التحديث؛ ستُعاد المحاولة تلقائياً • آخر قراءة: " + (_lastRefresh == DateTime.MinValue ? "لا توجد" : _lastRefresh.ToString("g")) + (sessionExpired ? " • أعد تسجيل الدخول" : ""), Color.FromArgb(255, 157, 157));
                }
                finally
                {
                    _busy = false;
                    _refresh.Enabled = _connected;
                    _connect.Enabled = !_connected;
                }
            }

            private void RenderDashboard()
            {
                _directNodes.Controls.Clear();
                _divisions.Controls.Clear();
                _units.Controls.Clear();
                _members.Controls.Clear();
                if (_structure == null)
                {
                    _rootSummary.Text = "لا توجد هيكلية على الخادم بعد. افتح تطبيق Android واتصل بالخادم لمزامنتها.";
                    _memberHeading.Text = "المنتسبون";
                    return;
                }
                var nodes = Maps(_structure, "nodes");
                var root = nodes.Find(n => StringValue(n, "id") == "root");
                if (root == null) return;
                var rootId = StringValue(root, "id");
                _rootSummary.Text = StringValue(root, "name") + "  •  " + NodesOfType(nodes, rootId, null).Count + " عناصر مباشرة  •  " + MembersAt(rootId).Count + " منتسبين مباشرين";
                AddNodeCard(_directNodes, root, rootId == _selectedNode, false);
                foreach (var node in nodes.Where(n => StringValue(n, "parent") == rootId && StringValue(n, "type") != "division" && StringValue(n, "type") != "employee"))
                    AddNodeCard(_directNodes, node, StringValue(node, "id") == _selectedNode, false);

                var divisions = NodesOfType(nodes, rootId, "division");
                if (String.IsNullOrEmpty(_selectedDivision) || divisions.All(n => StringValue(n, "id") != _selectedDivision))
                    _selectedDivision = divisions.Count > 0 ? StringValue(divisions[0], "id") : null;
                foreach (var division in divisions) AddNodeCard(_divisions, division, StringValue(division, "id") == _selectedDivision, true);

                var selectedDivision = divisions.Find(n => StringValue(n, "id") == _selectedDivision);
                var unitParent = selectedDivision == null ? rootId : StringValue(selectedDivision, "id");
                _unitHeading.Text = selectedDivision == null ? "الوحدات" : "وحدات " + StringValue(selectedDivision, "name");
                var children = nodes.Where(n => StringValue(n, "parent") == unitParent && StringValue(n, "type") != "employee").ToList();
                foreach (var node in children) AddNodeCard(_units, node, StringValue(node, "id") == _selectedNode, false);
                if (_selectedNode != rootId && !nodes.Any(n => StringValue(n, "id") == _selectedNode)) _selectedNode = rootId;
                var selected = nodes.Find(n => StringValue(n, "id") == _selectedNode) ?? root;
                _memberHeading.Text = "المنتسبون المرتبطون مباشرة بـ " + StringValue(selected, "name");
                var members = MembersAt(_selectedNode);
                foreach (var member in members) AddMemberCard(member, nodes);
                if (members.Count == 0) AddEmpty(_members, "لا يوجد منتسبون مرتبطون مباشرة بهذا المستوى.");
            }

            private List<Dictionary<string, object>> NodesOfType(List<Dictionary<string, object>> nodes, string parent, string type)
            {
                return nodes.Where(n => StringValue(n, "parent") == parent && (type == null || StringValue(n, "type") == type)).ToList();
            }

            private List<Dictionary<string, object>> MembersAt(string nodeId)
            {
                var people = Map(_structure, "people");
                var result = new List<Dictionary<string, object>>();
                if (people == null) return result;
                foreach (var entry in people)
                {
                    var record = entry.Value as Dictionary<string, object>;
                    var placements = ReadList(record, "places");
                    if (!placements.OfType<Dictionary<string, object>>().Any(p => StringValue(p, "node") == nodeId)) continue;
                    var account = _accounts.Find(a => StringValue(a, "username") == entry.Key);
                    result.Add(account ?? new Dictionary<string, object> { { "username", entry.Key }, { "name", entry.Key }, { "active", false } });
                }
                return result.OrderBy(a => StringValue(a, "name")).ToList();
            }

            private void AddNodeCard(FlowLayoutPanel parent, Dictionary<string, object> node, bool selected, bool isDivision)
            {
                var id = StringValue(node, "id");
                var name = StringValue(node, "name");
                var people = MembersAt(id);
                var card = new Panel { Width = 205, Height = 94, BackColor = selected ? Color.FromArgb(65, 57, 125) : UiSurfaceAlt, Margin = new Padding(5), Padding = new Padding(10), Cursor = Cursors.Hand };
                var caption = new Label { Text = TypeLabel(StringValue(node, "type")) + "  •  " + name, Dock = DockStyle.Top, Height = 30, TextAlign = ContentAlignment.MiddleRight, Font = new Font(Font.FontFamily, 11F, FontStyle.Bold), ForeColor = UiText, AutoEllipsis = true };
                var meta = new Label { Text = people.Count + " منتسباً مباشراً", Dock = DockStyle.Top, Height = 25, TextAlign = ContentAlignment.MiddleRight, ForeColor = Color.FromArgb(184, 194, 215) };
                var choose = new Button { Text = isDivision ? (selected ? "▾ عرض الوحدات" : "› عرض الوحدات") : "عرض المنتسبين", Dock = DockStyle.Bottom, Height = 28, Tag = id };
                choose.Click += (s, e) =>
                {
                    _selectedNode = id;
                    if (isDivision) _selectedDivision = id;
                    RenderDashboard();
                };
                card.Controls.Add(meta);
                card.Controls.Add(caption);
                card.Controls.Add(choose);
                parent.Controls.Add(card);
            }

            private void AddMemberCard(Dictionary<string, object> account, List<Dictionary<string, object>> nodes)
            {
                var username = StringValue(account, "username");
                var name = StringValue(account, "name");
                var active = Truth(account, "active");
                var card = new Button
                {
                    Width = 225,
                    Height = 76,
                    Text = (active ? "●  " : "○  ") + name + Environment.NewLine + username + "  •  " + RoleLabel(StringValue(account, "role")),
                    TextAlign = ContentAlignment.MiddleRight,
                    BackColor = UiSurfaceAlt,
                    ForeColor = UiText,
                    Tag = account
                };
                card.Click += (s, e) => ShowMemberProfile(account, nodes);
                _members.Controls.Add(card);
            }

            private void ShowMemberProfile(Dictionary<string, object> account, List<Dictionary<string, object>> nodes)
            {
                var username = StringValue(account, "username");
                var placements = ReadList(Map(_structure, "people") == null ? null : Map(_structure, "people").ContainsKey(username) ? Map(_structure, "people")[username] as Dictionary<string, object> : null, "places");
                var locations = new List<string>();
                foreach (var place in placements.OfType<Dictionary<string, object>>())
                {
                    var node = nodes.Find(n => StringValue(n, "id") == StringValue(place, "node"));
                    if (node != null) locations.Add(StringValue(node, "name"));
                }
                using (var profile = new Form())
                {
                    profile.Text = "ملف المنتسب";
                    profile.StartPosition = FormStartPosition.CenterParent;
                    profile.FormBorderStyle = FormBorderStyle.FixedDialog;
                    profile.MaximizeBox = false;
                    profile.MinimizeBox = false;
                    profile.Size = new Size(520, 330);
                    profile.RightToLeft = RightToLeft.Yes;
                    profile.RightToLeftLayout = true;
                    var info = new Label
                    {
                        Dock = DockStyle.Fill,
                        Padding = new Padding(24),
                        TextAlign = ContentAlignment.MiddleRight,
                        Font = new Font(Font.FontFamily, 12F),
                        Text = "الاسم: " + StringValue(account, "name") + Environment.NewLine +
                            "اسم الحساب: " + username + Environment.NewLine +
                            "الدور: " + RoleLabel(StringValue(account, "role")) + Environment.NewLine +
                            "الحالة: " + (Truth(account, "active") ? "نشط" : "غير نشط أو غير مربوط بحساب خادم") + Environment.NewLine +
                            "الارتباط التنظيمي: " + (locations.Count == 0 ? "غير محدد" : String.Join("، ", locations.ToArray())) + Environment.NewLine + Environment.NewLine +
                            "المحادثات الخاصة ومحتواها غير متاحة في برنامج الإدارة."
                    };
                    profile.Controls.Add(info);
                    ApplyWindowsTheme(profile);
                    profile.ShowDialog(this);
                }
            }

            private static string TypeLabel(string type)
            {
                switch (type)
                {
                    case "dept": return "قسم";
                    case "division": return "شعبة";
                    case "unit": return "وحدة";
                    case "section": return "قسم وحدة";
                    case "personnel": return "الذاتية";
                    case "custom": return "عنصر";
                    default: return "";
                }
            }

            private static string RoleLabel(string role)
            {
                switch (role)
                {
                    case "manager": return "مدير";
                    case "head": return "رئيس";
                    case "assistant": return "معاون";
                    case "member": return "منتسب";
                    case "developer": return "مطوّر";
                    default: return "حساب";
                }
            }

            private static void AddEmpty(FlowLayoutPanel panel, string message)
            {
                panel.Controls.Add(new Label { Text = message, Width = 500, Height = 42, TextAlign = ContentAlignment.MiddleRight, ForeColor = Color.FromArgb(170, 183, 205) });
            }

            private void SetConnection(string text, Color color)
            {
                _connection.Text = text;
                _connection.ForeColor = color;
            }
        }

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
                ApplyWindowsTheme(this);
                Height = 120 + rows.Count * 48;
                AcceptButton = confirm;
                CancelButton = cancel;
            }

            private bool ValidateInput()
            {
                if (String.IsNullOrEmpty(_pfxPassword.Text))
                    return ShowValidationError("أدخل كلمة مرور ملف PFX.");
                // شهادة جديدة تحتاج 12 حرفاً؛ الموجودة تُفتح بكلمة مرورها الأصلية ويتحقق السكربت منها
                if (_requiresPfxConfirmation && _pfxPassword.Text.Length < 12)
                    return ShowValidationError("لإنشاء شهادة جديدة، كلمة مرور PFX يجب أن تتكون من 12 حرفاً على الأقل.");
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
                ApplyWindowsTheme(dialog);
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
                return Adapter.Name + " (" + Adapter.NetworkInterfaceType + ")" +
                    (Adapter.OperationalStatus == OperationalStatus.Up ? "" : " — غير متصلة");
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

        // شاشة البداية (A113): دخولان، المدير يرى كل شيء، والمطوّر يرى الهيكل بلا محتوى.
        // كل دخول يفتح التطبيق نفسه من خادم المؤسسة في نافذة Edge بملف تعريف مستقل،
        // فتبقى جلسة المدير وجلسة المطوّر منفصلتين، والخادم يفرض صلاحيات كل حساب.
        private void BuildLogin()
        {
            InitializeNetworkSettingsDialog();
            ShowStartScreen();
        }

        private void ShowStartScreen()
        {
            var page = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24), ColumnCount = 1, RowCount = 4 };
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 120));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
            var title = new Label
            {
                Text = "عقلي الثاني على هذا الكمبيوتر",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.BottomCenter,
                Font = new Font(Font.FontFamily, 22F, FontStyle.Bold)
            };
            var hint = new Label
            {
                Text = "اختر طريقة الدخول",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Color.DarkGray
            };
            var choices = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight, // النافذة معكوسة (RTL) فيبدأ الترتيب من اليمين
                Padding = new Padding(16),
                WrapContents = true
            };
            choices.Controls.Add(MakeTile("login-manager", "دخول المدير", "👑", "يرى كل شيء: المحادثات والنقاط والتقارير والإدارة", 260, 190, () => ShowTiles(true)));
            choices.Controls.Add(MakeTile("login-developer", "دخول المطوّر", "🧭", "يرى الهيكل والمجموعات بلا محتوى، بما يسمح به المدير", 260, 190, () => ShowTiles(false)));
            // التوسيط: هامش متساوٍ على الجانبين
            choices.Resize += (s, e) =>
            {
                var used = choices.Controls.Cast<Control>().Sum(c => c.Width + c.Margin.Horizontal);
                var side = Math.Max(16, (choices.ClientSize.Width - used) / 2);
                choices.Padding = new Padding(side, 24, side, 16);
            };
            var version = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.DarkGray };
            page.Controls.Add(title, 0, 0);
            page.Controls.Add(hint, 0, 1);
            page.Controls.Add(choices, 0, 2);
            page.Controls.Add(version, 0, 3);
            ShowLauncherPage(page);
            var ignored = ShowWebVersionAsync(version);
        }

        private void ShowTiles(bool manager)
        {
            var page = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 3 };
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            var header = new Panel { Dock = DockStyle.Fill };
            var title = new Label
            {
                Text = manager ? "👑 المدير" : "🧭 المطوّر (للقراءة فقط)",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight,
                Font = new Font(Font.FontFamily, 16F, FontStyle.Bold)
            };
            var switchLogin = new Button { Text = "تبديل الدخول", Dock = DockStyle.Left, Width = 140 };
            switchLogin.Click += (s, e) => ShowStartScreen();
            header.Controls.Add(title);
            header.Controls.Add(switchLogin);
            _launcherIcons = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                FlowDirection = FlowDirection.LeftToRight, // النافذة معكوسة (RTL) فيبدأ الترتيب من اليمين
                Padding = new Padding(16),
                WrapContents = true
            };
            if (manager)
            {
                // نسخة من تطبيق المدير: كل مربع يفتح شاشته من التطبيق نفسه
                AddAppTile("المحادثات", "💬", "chats", true);
                AddAppTile("المهام", "📌", "tasks", true);
                AddAppTile("المنتسبين", "👥", "staff", true);
                AddAppTile("النقاط", "⭐", "points", true);
                AddAppTile("التقارير", "📊", "reports", true);
                AddAppTile("العقل", "🧠", "mind", true);
                AddAppTile("المؤسسة", "🏢", "org", true);
                AddAppTile("الإعدادات", "⚙", "settings", true);
                _launcherIcons.Controls.Add(MakeTile("organization-structure", "هيكل المؤسسة", null, "تعديل الهيكل على الخادم", 190, 140, ShowOrganizationStructure, CreateStructureIcon()));
            }
            else
            {
                AddAppTile("النظرة", "🧭", "chats", false);
                AddAppTile("الإعدادات", "⚙", "settings", false);
            }
            // يبقيان للدخولين: الشبكة وتحديث التطبيقات
            _launcherIcons.Controls.Add(MakeTile("network", "Network", null, "الشبكة وعنوان الخادم والحسابات", 190, 140, ShowNetworkSettings, CreateLauncherIcon(false)));
            _launcherIcons.Controls.Add(MakeTile("app-updates", "تحديث التطبيقات", null, "نسخ الويب والهاتف", 190, 140, ShowAppUpdates, CreateLauncherIcon(true)));
            var note = new Label
            {
                Text = manager
                    ? "أول مرة: سجّل الدخول في النافذة بحساب المدير، ويبقى الدخول محفوظاً لهذا الخيار."
                    : "أول مرة: سجّل الدخول في النافذة بحساب المطوّر. ما يراه يقرره المدير من الإعدادات ← «ما يراه المطوّر».",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Color.DarkGray
            };
            page.Controls.Add(header, 0, 0);
            page.Controls.Add(_launcherIcons, 0, 1);
            page.Controls.Add(note, 0, 2);
            ShowLauncherPage(page);
        }

        private void ShowLauncherPage(Control page)
        {
            var old = _launcherPage;
            Controls.Clear();
            Controls.Add(page);
            _launcherPage = page;
            ApplyWindowsTheme(page);
            // المربعات بلون واحد هادئ (الثيم يلوّن بعض الأزرار بلون التمييز فتختفي أيقونتها)
            foreach (var tile in AllControls(page).OfType<Button>().Where(b => "tile".Equals(b.Tag)))
            {
                tile.BackColor = UiSurfaceAlt;
                tile.FlatAppearance.MouseOverBackColor = Color.FromArgb(52, 66, 104);
            }
            if (old != null && old != page) old.Dispose();
        }

        private static IEnumerable<Control> AllControls(Control root)
        {
            foreach (Control child in root.Controls)
            {
                yield return child;
                foreach (var inner in AllControls(child)) yield return inner;
            }
        }

        private void AddAppTile(string text, string emoji, string route, bool manager)
        {
            _launcherIcons.Controls.Add(MakeTile("app-" + route, text, emoji, null, 190, 140, () => OpenAppWindow(route, manager)));
        }

        private Button MakeTile(string name, string text, string emoji, string tip, int width, int height, Action onClick, Image image = null)
        {
            var button = new Button
            {
                Name = name,
                AccessibleName = text,
                Text = text,
                Width = width,
                Height = height,
                Margin = new Padding(10),
                Font = new Font(Font.FontFamily, 11F, FontStyle.Bold),
                TextAlign = ContentAlignment.BottomCenter,
                Image = image ?? CreateEmojiIcon(emoji, height > 160 ? 64 : 48),
                ImageAlign = ContentAlignment.TopCenter,
                TextImageRelation = TextImageRelation.ImageAboveText,
                Cursor = Cursors.Hand,
                Tag = "tile"
            };
            if (!String.IsNullOrEmpty(tip)) new ToolTip().SetToolTip(button, tip);
            button.Click += (s, e) => onClick();
            return button;
        }

        private static Bitmap CreateEmojiIcon(string emoji, int size)
        {
            var bitmap = new Bitmap(size, size);
            using (var graphics = Graphics.FromImage(bitmap))
            using (var font = new Font("Segoe UI Emoji", size * 0.5f, GraphicsUnit.Pixel))
            {
                graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                TextRenderer.DrawText(graphics, emoji ?? "", font, new Rectangle(0, 0, size, size), UiText,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            return bitmap;
        }

        private string LocalAppUrl(string route)
        {
            if (_serverUrl == null || String.IsNullOrWhiteSpace(_serverUrl.Text)) UpdateLocalAdminAddress();
            var baseUrl = _serverUrl == null || String.IsNullOrWhiteSpace(_serverUrl.Text) ? "http://127.0.0.1:8081" : _serverUrl.Text.Trim().TrimEnd('/');
            return baseUrl + "/#/" + route;
        }

        // نافذة تطبيق (بلا شريط عنوان المتصفح) من خادم المؤسسة على هذا الجهاز؛ ملف تعريف منفصل لكل دخول
        private void OpenAppWindow(string route, bool manager)
        {
            var url = LocalAppUrl(route);
            var profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AqliSecond", manager ? "app-manager" : "app-developer");
            var edge = FindEdge();
            try
            {
                if (edge != null)
                {
                    Directory.CreateDirectory(profile);
                    Process.Start(new ProcessStartInfo(edge,
                        "--app=\"" + url + "\" --user-data-dir=\"" + profile + "\" --no-first-run --no-default-browser-check --lang=ar --disable-features=Translate")
                    { UseShellExecute = false });
                }
                else Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "تعذّر فتح التطبيق: " + ex.Message, "عقلي الثاني", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private static string FindEdge()
        {
            var candidates = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "Edge", "Application", "msedge.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft", "Edge", "Application", "msedge.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Edge", "Application", "msedge.exe")
            };
            return candidates.FirstOrDefault(File.Exists);
        }

        // رقم نسخة التطبيق على الخادم مقابل آخر نسخة منشورة، ليعرف المدير هل يحدّث نسخة الخادم
        private async Task ShowWebVersionAsync(Label label)
        {
            label.Text = "أقرأ رقم نسخة التطبيق…";
            Func<string, string> versionOf = text =>
            {
                var m = System.Text.RegularExpressions.Regex.Match(text ?? "", @"const VERSION = (\d+)");
                return m.Success ? m.Groups[1].Value : "";
            };
            string local = "", published = "";
            using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(6) })
            {
                try { local = versionOf(await client.GetStringAsync(LocalAppUrl("").Replace("/#/", "/sw.js"))); } catch { }
                try { published = versionOf(await client.GetStringAsync("https://youtup66-bit.github.io/second-mind-app/dev/sw.js")); } catch { }
            }
            if (label.IsDisposed) return;
            if (local == "") { label.Text = "خادم المؤسسة لا يعمل على هذا الجهاز. شغّله من Network."; return; }
            int l, p;
            if (Int32.TryParse(local, out l) && Int32.TryParse(published, out p) && p > l)
                label.Text = "نسخة التطبيق على الخادم " + l + "، وآخر نسخة منشورة " + p + ". حدّث نسخة الخادم من «تحديث التطبيقات» ليطابق الهاتف.";
            else label.Text = "نسخة التطبيق على الخادم: " + local;
        }

        private static Bitmap CreateStructureIcon()
        {
            var bitmap = new Bitmap(48, 48);
            using (var graphics = Graphics.FromImage(bitmap))
            using (var pen = new Pen(UiAccent, 2.5f))
            using (var brush = new SolidBrush(UiAccent))
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.DrawLine(pen, 24, 13, 24, 24);
                graphics.DrawLine(pen, 11, 24, 37, 24);
                graphics.DrawLine(pen, 11, 24, 11, 34);
                graphics.DrawLine(pen, 24, 24, 24, 34);
                graphics.DrawLine(pen, 37, 24, 37, 34);
                graphics.FillEllipse(brush, 18, 6, 12, 12);
                graphics.FillEllipse(brush, 5, 31, 12, 12);
                graphics.FillEllipse(brush, 18, 31, 12, 12);
                graphics.FillEllipse(brush, 31, 31, 12, 12);
            }
            return bitmap;
        }

        private void ShowOrganizationStructure()
        {
            if (_serverUrl == null || String.IsNullOrWhiteSpace(_serverUrl.Text)) UpdateLocalAdminAddress();
            var view = new OrganizationStructureDialog(_serverUrl == null ? "http://127.0.0.1:8081" : _serverUrl.Text.Trim())
            {
                TopLevel = false,
                FormBorderStyle = FormBorderStyle.None,
                Dock = DockStyle.Fill,
                ShowInTaskbar = false
            };
            ShowEmbeddedPage(view, "هيكل المؤسسة", () => view.Dispose());
        }

        private void ShowAppUpdates()
        {
            // صفحة التحديثات تعمل على المجلد الذي يختاره المدير؛ مجلد المشروع اختياري (لعرض رقم الإصدار الحالي فقط)
            var updatesView = new AppUpdatesDialog(FindProjectRoot())
            {
                TopLevel = false,
                FormBorderStyle = FormBorderStyle.None,
                Dock = DockStyle.Fill,
                ShowInTaskbar = false
            };
            ShowEmbeddedPage(updatesView, "مركز تحديث التطبيقات", () => updatesView.Dispose());
        }

        private void ShowEmbeddedPage(Form view, string titleText, Action onReturn)
        {
            view.MinimumSize = Size.Empty;
            var host = new Panel { Dock = DockStyle.Fill, BackColor = UiBg };
            var header = new Panel { Dock = DockStyle.Top, Height = 56, BackColor = UiSurface };
            var back = new Button
            {
                Text = "رجوع",
                Dock = DockStyle.Right,
                Width = 105,
                FlatStyle = FlatStyle.Flat,
                BackColor = UiSurfaceAlt,
                ForeColor = UiText,
                Font = new Font(Font, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            back.FlatAppearance.BorderSize = 0;
            var title = new Label
            {
                Text = titleText,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = UiText,
                Font = new Font(Font.FontFamily, 13F, FontStyle.Bold),
                Padding = new Padding(12, 0, 12, 0)
            };
            header.Controls.Add(title);
            header.Controls.Add(back);
            host.Controls.Add(view);
            host.Controls.Add(header);
            Controls.Clear();
            Controls.Add(host);
            view.Show();
            back.Click += (s, e) =>
            {
                view.Hide();
                host.Controls.Remove(view);
                Controls.Clear();
                host.Dispose();
                if (onReturn != null) onReturn();
                if (_launcherPage != null) Controls.Add(_launcherPage);
            };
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
            private readonly DataGridView _localApks;
            private readonly DataGridView _localWebFiles;
            private readonly DataGridView _webReleases;
            private string _adminToken;
            private readonly Label _apkFolderLabel;
            private readonly Label _webFolderLabel;
            private readonly Label _status;
            private string _apkFolder;
            private string _webFolder;               // مجلد النسخة المحددة للرفع
            private List<FileInfo> _webFiles = new List<FileInfo>(); // ملفات النسخة المحددة
            private bool _loadingWebLibrary;

            public AppUpdatesDialog(string root)
            {
                _root = root;
                Text = "مركز تحديث التطبيقات";
                StartPosition = FormStartPosition.CenterParent;
                MinimumSize = new Size(900, 620);
                Size = new Size(1120, 760);
                RightToLeft = RightToLeft.Yes;
                RightToLeftLayout = true;
                Font = SystemFonts.MessageBoxFont;
                BackColor = Color.FromArgb(15, 23, 42);
                ForeColor = Color.FromArgb(232, 238, 248);

                var layout = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    Padding = new Padding(20),
                    ColumnCount = 1,
                    RowCount = 5,
                    BackColor = BackColor
                };
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 285));
                layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));

                var header = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    ColumnCount = 1,
                    RowCount = 2,
                    BackColor = BackColor
                };
                header.RowStyles.Add(new RowStyle(SizeType.Percent, 58));
                header.RowStyles.Add(new RowStyle(SizeType.Percent, 42));
                header.Controls.Add(new Label
                {
                    Text = "مركز تحديث التطبيقات",
                    Dock = DockStyle.Fill,
                    TextAlign = ContentAlignment.BottomRight,
                    Font = new Font(Font, FontStyle.Bold),
                    ForeColor = Color.FromArgb(245, 247, 255)
                }, 0, 0);
                header.Controls.Add(new Label
                {
                    Text = "اختر ملف APK من مجلدك ثم ارفعه إلى قناة التطبيق المناسبة.",
                    Dock = DockStyle.Fill,
                    TextAlign = ContentAlignment.TopRight,
                    ForeColor = Color.FromArgb(155, 169, 193)
                }, 0, 1);
                var historyActions = new FlowLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    FlowDirection = FlowDirection.RightToLeft,
                    WrapContents = false,
                    BackColor = Color.FromArgb(23, 34, 59),
                    Padding = new Padding(10, 4, 10, 4)
                };
                _branch = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
                _branch.Items.AddRange(new object[] { "dev", "main" });
                _branch.SelectedIndex = 0;
                _branch.BackColor = Color.FromArgb(35, 49, 77);
                _branch.ForeColor = Color.White;
                _branch.SelectedIndexChanged += async (s, e) => await LoadHistoryAsync();
                var refresh = new Button { Text = "تحديث السجل", Width = 125, Height = 34 };
                refresh.Click += async (s, e) => await LoadHistoryAsync();
                StyleActionButton(refresh, false);
                historyActions.Controls.Add(new Label { Text = "قناة التحديث", AutoSize = true, ForeColor = ForeColor, Padding = new Padding(8, 10, 2, 0) });
                historyActions.Controls.Add(_branch);
                historyActions.Controls.Add(refresh);
                var refreshApk = new Button { Text = "تحديث سجل APK", Width = 135, Height = 34 };
                refreshApk.Click += async (s, e) => await LoadApkHistoryAsync();
                StyleActionButton(refreshApk, false);
                historyActions.Controls.Add(refreshApk);
                var publishWeb = new Button { Text = "نشر GitHub Pages", Width = 165, Height = 34 };
                publishWeb.Click += async (s, e) => await PublishWebUpdateAsync();
                StyleActionButton(publishWeb, false);
                var buildApk = new Button { Text = "بناء APK", Width = 120, Height = 34 };
                buildApk.Click += (s, e) => OpenAndroidBuild();
                StyleActionButton(buildApk, false);
                historyActions.Controls.Add(publishWeb);
                historyActions.Controls.Add(buildApk);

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
                StyleGrid(_history);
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
                StyleGrid(_apkHistory);
                _localApks = new DataGridView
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
                _localApks.Columns.Add(new DataGridViewTextBoxColumn { Name = "local-apk-name", HeaderText = "ملف APK", FillWeight = 55 });
                _localApks.Columns.Add(new DataGridViewTextBoxColumn { Name = "local-apk-size", HeaderText = "الحجم", FillWeight = 20 });
                _localApks.Columns.Add(new DataGridViewTextBoxColumn { Name = "local-apk-date", HeaderText = "آخر تعديل", FillWeight = 25 });
                StyleGrid(_localApks);
                var historyTabs = new TabControl { Dock = DockStyle.Fill };
                historyTabs.BackColor = Color.FromArgb(23, 34, 59);
                historyTabs.ForeColor = Color.FromArgb(232, 238, 248);
                var webHistoryTab = new TabPage("تاريخ الويب من GitHub");
                webHistoryTab.Controls.Add(_history);
                var apkHistoryTab = new TabPage("ملفات APK على الخادم");
                apkHistoryTab.Controls.Add(_apkHistory);
                // نسخ المتصفح المحفوظة على الخادم: يختار المدير نسخة فيشغّلها الخادم للمتصفحات
                _webReleases = new DataGridView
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
                _webReleases.Columns.Add(new DataGridViewTextBoxColumn { Name = "web-rel-state", HeaderText = "الحالة", FillWeight = 16 });
                _webReleases.Columns.Add(new DataGridViewTextBoxColumn { Name = "web-rel-version", HeaderText = "الإصدار", FillWeight = 12 });
                _webReleases.Columns.Add(new DataGridViewTextBoxColumn { Name = "web-rel-name", HeaderText = "الاسم", FillWeight = 30 });
                _webReleases.Columns.Add(new DataGridViewTextBoxColumn { Name = "web-rel-date", HeaderText = "تاريخ الرفع", FillWeight = 20 });
                _webReleases.Columns.Add(new DataGridViewTextBoxColumn { Name = "web-rel-size", HeaderText = "الحجم", FillWeight = 12 });
                StyleGrid(_webReleases);
                _webReleases.CellDoubleClick += async (s, e) => { if (e.RowIndex >= 0) await UseWebReleaseAsync(); };
                var webReleaseActions = new FlowLayoutPanel
                {
                    Dock = DockStyle.Top,
                    Height = 46,
                    FlowDirection = FlowDirection.RightToLeft,
                    WrapContents = false,
                    BackColor = Color.FromArgb(23, 34, 59),
                    Padding = new Padding(6, 4, 6, 4)
                };
                var refreshWebReleases = new Button { Text = "تحديث القائمة", Width = 130, Height = 34 };
                refreshWebReleases.Click += async (s, e) => await LoadWebReleasesAsync();
                StyleActionButton(refreshWebReleases, false);
                var useWebRelease = new Button { Text = "تشغيل النسخة المحددة", Width = 190, Height = 34 };
                useWebRelease.Click += async (s, e) => await UseWebReleaseAsync();
                StyleActionButton(useWebRelease, true);
                webReleaseActions.Controls.Add(useWebRelease);
                webReleaseActions.Controls.Add(refreshWebReleases);
                var webReleasesTab = new TabPage("نسخ المتصفح على الخادم");
                webReleasesTab.Controls.Add(_webReleases);
                webReleasesTab.Controls.Add(webReleaseActions);
                historyTabs.TabPages.Add(webReleasesTab);
                historyTabs.TabPages.Add(webHistoryTab);
                historyTabs.TabPages.Add(apkHistoryTab);
                foreach (TabPage page in historyTabs.TabPages)
                {
                    page.BackColor = Color.FromArgb(23, 34, 59);
                    page.ForeColor = Color.FromArgb(232, 238, 248);
                }
                var chooseApkFolder = new Button { Text = "اختيار مجلد APK", Width = 145, Height = 36 };
                chooseApkFolder.Click += (s, e) => ChooseApkFolder();
                StyleActionButton(chooseApkFolder, false);
                var uploadApk = new Button { Text = "رفع الإصدار المحدد", Width = 190, Height = 38 };
                uploadApk.Click += async (s, e) => await UploadApkAsync();
                StyleActionButton(uploadApk, true);
                _apkFolderLabel = new Label
                {
                    Dock = DockStyle.Fill,
                    TextAlign = ContentAlignment.MiddleRight,
                    AutoEllipsis = true,
                    ForeColor = Color.FromArgb(160, 174, 198),
                    Text = "لم يُحدّد مجلد بعد."
                };
                var uploadCard = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    ColumnCount = 1,
                    RowCount = 3,
                    Padding = new Padding(14),
                    BackColor = Color.FromArgb(23, 34, 59)
                };
                uploadCard.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
                uploadCard.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
                uploadCard.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                var uploadHeading = new Label
                {
                    Text = "رفع نسخة Android",
                    Dock = DockStyle.Fill,
                    TextAlign = ContentAlignment.MiddleRight,
                    Font = new Font(Font, FontStyle.Bold),
                    ForeColor = Color.FromArgb(245, 247, 255)
                };
                var folderRow = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    ColumnCount = 3,
                    RowCount = 1,
                    BackColor = uploadCard.BackColor
                };
                folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 155));
                folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200));
                folderRow.Controls.Add(chooseApkFolder, 0, 0);
                folderRow.Controls.Add(_apkFolderLabel, 1, 0);
                folderRow.Controls.Add(uploadApk, 2, 0);
                uploadCard.Controls.Add(uploadHeading, 0, 0);
                uploadCard.Controls.Add(folderRow, 0, 1);
                uploadCard.Controls.Add(_localApks, 0, 2);

                _localWebFiles = new DataGridView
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
                // الجدول يعرض مجلدات النسخ (web-271، web-272...) في مكتبة النسخ، لا ملفات نسخة واحدة
                _localWebFiles.Columns.Add(new DataGridViewTextBoxColumn { Name = "web-ver-folder", HeaderText = "مجلد النسخة", FillWeight = 34 });
                _localWebFiles.Columns.Add(new DataGridViewTextBoxColumn { Name = "web-ver-number", HeaderText = "الإصدار", FillWeight = 14 });
                _localWebFiles.Columns.Add(new DataGridViewTextBoxColumn { Name = "web-ver-files", HeaderText = "الملفات", FillWeight = 14 });
                _localWebFiles.Columns.Add(new DataGridViewTextBoxColumn { Name = "web-ver-size", HeaderText = "الحجم", FillWeight = 14 });
                _localWebFiles.Columns.Add(new DataGridViewTextBoxColumn { Name = "web-ver-date", HeaderText = "آخر تعديل", FillWeight = 24 });
                StyleGrid(_localWebFiles);
                _localWebFiles.SelectionChanged += (s, e) =>
                {
                    if (_loadingWebLibrary || _localWebFiles.SelectedRows.Count == 0) return;
                    var path = Convert.ToString(_localWebFiles.SelectedRows[0].Tag);
                    if (!String.IsNullOrEmpty(path)) LoadWebFolder(path);
                };
                var chooseWebFolder = new Button { Text = "اختيار مجلد النسخ", Width = 190, Height = 36 };
                chooseWebFolder.Click += (s, e) => ChooseWebFolder();
                StyleActionButton(chooseWebFolder, false);
                var uploadWeb = new Button { Text = "رفع وتفعيل للمتصفح", Width = 190, Height = 38 };
                uploadWeb.Click += async (s, e) => await UploadWebUpdateAsync();
                StyleActionButton(uploadWeb, true);
                _webFolderLabel = new Label
                {
                    Dock = DockStyle.Fill,
                    TextAlign = ContentAlignment.MiddleRight,
                    AutoEllipsis = true,
                    ForeColor = Color.FromArgb(160, 174, 198),
                    Text = "اختر مجلد النسخ (مثل aqli-releases\\web)، ثم حدّد النسخة من الجدول."
                };
                var webCard = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    ColumnCount = 1,
                    RowCount = 3,
                    Padding = new Padding(14),
                    BackColor = Color.FromArgb(23, 34, 59)
                };
                webCard.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
                webCard.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
                webCard.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                webCard.Controls.Add(new Label
                {
                    Text = "رفع نسخة المتصفح إلى خادم المؤسسة",
                    Dock = DockStyle.Fill,
                    TextAlign = ContentAlignment.MiddleRight,
                    Font = new Font(Font, FontStyle.Bold),
                    ForeColor = Color.FromArgb(245, 247, 255)
                }, 0, 0);
                var webFolderRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, BackColor = webCard.BackColor };
                webFolderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200));
                webFolderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                webFolderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200));
                webFolderRow.Controls.Add(chooseWebFolder, 0, 0);
                webFolderRow.Controls.Add(_webFolderLabel, 1, 0);
                webFolderRow.Controls.Add(uploadWeb, 2, 0);
                webCard.Controls.Add(webFolderRow, 0, 1);
                webCard.Controls.Add(_localWebFiles, 0, 2);
                var uploadTabs = new TabControl { Dock = DockStyle.Fill, BackColor = Color.FromArgb(23, 34, 59), ForeColor = Color.White };
                var browserUploadTab = new TabPage("نسخة المتصفح") { BackColor = Color.FromArgb(23, 34, 59), ForeColor = Color.White };
                var phoneUploadTab = new TabPage("تطبيق الهاتف (APK)") { BackColor = Color.FromArgb(23, 34, 59), ForeColor = Color.White };
                browserUploadTab.Controls.Add(webCard);
                phoneUploadTab.Controls.Add(uploadCard);
                uploadTabs.TabPages.Add(browserUploadTab);
                uploadTabs.TabPages.Add(phoneUploadTab);
                var historyHeading = new Label
                {
                    Text = "سجل الإصدارات",
                    Dock = DockStyle.Top,
                    Height = 28,
                    TextAlign = ContentAlignment.MiddleRight,
                    Font = new Font(Font, FontStyle.Bold),
                    ForeColor = Color.FromArgb(220, 228, 243)
                };
                var historyPanel = new Panel { Dock = DockStyle.Fill, BackColor = BackColor };
                historyTabs.Dock = DockStyle.Fill;
                historyPanel.Controls.Add(historyTabs);
                historyPanel.Controls.Add(historyHeading);
                _status = new Label
                {
                    Dock = DockStyle.Fill,
                    TextAlign = ContentAlignment.MiddleRight,
                    AutoEllipsis = true,
                    ForeColor = Color.FromArgb(160, 174, 198)
                };

                layout.Controls.Add(header, 0, 0);
                layout.Controls.Add(historyActions, 0, 1);
                layout.Controls.Add(uploadTabs, 0, 2);
                layout.Controls.Add(historyPanel, 0, 3);
                layout.Controls.Add(_status, 0, 4);
                Controls.Add(layout);
                var savedApkFolder = SettingsFilePath("apk-folder.txt");
                if (File.Exists(savedApkFolder))
                {
                    var savedPath = File.ReadAllText(savedApkFolder).Trim();
                    if (Directory.Exists(savedPath)) LoadApkFolder(savedPath);
                }
                var savedWebFolder = SettingsFilePath("web-folder.txt");
                if (File.Exists(savedWebFolder))
                {
                    var savedPath = File.ReadAllText(savedWebFolder).Trim();
                    if (Directory.Exists(savedPath)) LoadWebLibrary(savedPath);
                }
                Shown += async (s, e) => await LoadHistoryAsync();
            }

            private static void StyleGrid(DataGridView grid)
            {
                grid.EnableHeadersVisualStyles = false;
                grid.BorderStyle = BorderStyle.None;
                grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
                grid.GridColor = Color.FromArgb(43, 58, 88);
                grid.BackgroundColor = Color.FromArgb(23, 34, 59);
                grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
                grid.ColumnHeadersHeight = 36;
                grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(34, 48, 77);
                grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(231, 237, 249);
                grid.ColumnHeadersDefaultCellStyle.Font = new Font(SystemFonts.MessageBoxFont, FontStyle.Bold);
                grid.DefaultCellStyle.BackColor = Color.FromArgb(23, 34, 59);
                grid.DefaultCellStyle.ForeColor = Color.FromArgb(220, 228, 243);
                grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(84, 74, 168);
                grid.DefaultCellStyle.SelectionForeColor = Color.White;
                grid.DefaultCellStyle.Padding = new Padding(7, 0, 7, 0);
                grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(27, 40, 67);
                grid.RowTemplate.Height = 34;
            }

            private static void StyleActionButton(Button button, bool primary)
            {
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderSize = 0;
                button.UseVisualStyleBackColor = false;
                button.BackColor = primary
                    ? Color.FromArgb(111, 91, 220)
                    : Color.FromArgb(40, 55, 84);
                button.ForeColor = Color.White;
                button.Font = new Font(SystemFonts.MessageBoxFont, FontStyle.Bold);
                button.Cursor = Cursors.Hand;
                button.Margin = new Padding(4, 0, 4, 0);
            }

            private void ChooseApkFolder()
            {
                using (var folder = new FolderBrowserDialog())
                {
                    folder.Description = "اختر المجلد الذي يحتوي ملفات APK الجاهزة للرفع";
                    folder.ShowNewFolderButton = false;
                    if (Directory.Exists(_apkFolder)) folder.SelectedPath = _apkFolder;
                    if (folder.ShowDialog(this) == DialogResult.OK) LoadApkFolder(folder.SelectedPath);
                }
            }

            private void ChooseWebFolder()
            {
                using (var folder = new FolderBrowserDialog())
                {
                    folder.Description = "اختر مجلد النسخ الذي يحتوي مجلدات مثل web-271 وweb-272 (أو مجلد نسخة واحدة)";
                    folder.ShowNewFolderButton = false;
                    var savedLibrary = SettingsFilePath("web-folder.txt");
                    var current = File.Exists(savedLibrary) ? File.ReadAllText(savedLibrary).Trim() : "";
                    if (Directory.Exists(current)) folder.SelectedPath = current;
                    if (folder.ShowDialog(this) == DialogResult.OK) LoadWebLibrary(folder.SelectedPath);
                }
            }

            private static bool IsWebUploadDirectory(string name)
            {
                return new[] { "js", "css", "icons", "assets", "fonts", "images", "models", "audio", "sounds" }
                    .Contains(name, StringComparer.OrdinalIgnoreCase);
            }

            private static bool IsWebUploadExtension(string path)
            {
                var extension = Path.GetExtension(path);
                return new[] { ".html", ".js", ".mjs", ".css", ".json", ".webmanifest", ".svg", ".png", ".jpg", ".jpeg", ".webp", ".ico", ".woff", ".woff2", ".ttf", ".otf", ".wasm", ".bin", ".mp3", ".ogg", ".wav" }
                    .Contains(extension, StringComparer.OrdinalIgnoreCase);
            }

            private static void CollectWebFiles(string root, string folder, List<FileInfo> files)
            {
                foreach (var file in Directory.GetFiles(folder, "*", SearchOption.TopDirectoryOnly))
                {
                    var relative = file.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (relative.IndexOf(Path.DirectorySeparatorChar) >= 0 || relative.IndexOf(Path.AltDirectorySeparatorChar) >= 0) continue;
                    if (new[] { "index.html", "sw.js", "manifest.webmanifest" }.Contains(relative, StringComparer.OrdinalIgnoreCase))
                    {
                        var info = new FileInfo(file);
                        if ((info.Attributes & FileAttributes.ReparsePoint) == 0) files.Add(info);
                    }
                }

                foreach (var directory in Directory.GetDirectories(folder, "*", SearchOption.TopDirectoryOnly))
                {
                    var name = Path.GetFileName(directory);
                    var attributes = File.GetAttributes(directory);
                    if (name.StartsWith(".", StringComparison.Ordinal) || (attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if (folder == root && !IsWebUploadDirectory(name)) continue;
                    CollectWebFiles(root, directory, files);
                }

                if (folder == root) return;
                foreach (var file in Directory.GetFiles(folder, "*", SearchOption.TopDirectoryOnly))
                {
                    var relative = file.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Replace(Path.DirectorySeparatorChar, '/').Replace(Path.AltDirectorySeparatorChar, '/');
                    var info = new FileInfo(file);
                    if (relative.Split('/').Any(part => part.StartsWith(".", StringComparison.Ordinal)) ||
                        (info.Attributes & FileAttributes.ReparsePoint) != 0 || !IsWebUploadExtension(file)) continue;
                    files.Add(info);
                }
            }

            private static string WebRelativePath(string root, string file)
            {
                return file.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    .Replace(Path.DirectorySeparatorChar, '/').Replace(Path.AltDirectorySeparatorChar, '/');
            }

            private void LoadWebFolder(string folderPath)
            {
                try
                {
                    var fullPath = Path.GetFullPath(folderPath);
                    var files = new List<FileInfo>();
                    CollectWebFiles(fullPath, fullPath, files);
                    files = files.GroupBy(file => WebRelativePath(fullPath, file.FullName), StringComparer.OrdinalIgnoreCase)
                        .Select(group => group.First()).OrderBy(file => WebRelativePath(fullPath, file.FullName), StringComparer.OrdinalIgnoreCase).ToList();
                    var required = new[] { "index.html", "sw.js", "manifest.webmanifest" };
                    var missing = required.Where(name => !files.Any(file => String.Equals(WebRelativePath(fullPath, file.FullName), name, StringComparison.OrdinalIgnoreCase))).ToList();
                    if (missing.Count > 0) throw new InvalidOperationException("المجلد لا يحتوي الملفات الأساسية: " + String.Join("، ", missing.ToArray()));
                    if (files.Count > 800) throw new InvalidOperationException("عدد ملفات نسخة الويب يتجاوز 800 ملف.");
                    if (files.Any(file => file.Length < 1 || file.Length > 32L * 1024 * 1024) || files.Sum(file => file.Length) > 180L * 1024 * 1024)
                        throw new InvalidOperationException("حجم ملف أو مجموع نسخة الويب يتجاوز الحد المسموح (180 MB إجمالاً).");

                    var sw = File.ReadAllText(Path.Combine(fullPath, "sw.js"));
                    var versionMatch = System.Text.RegularExpressions.Regex.Match(sw, @"(?:const|let)\s+VERSION\s*=\s*['""]?(\d+)");
                    if (!versionMatch.Success) throw new InvalidOperationException("تعذر قراءة رقم VERSION من sw.js.");
                    var version = versionMatch.Groups[1].Value;
                    _webFiles = files;
                    _webFolder = fullPath;
                    _webFolderLabel.Text = "المحددة: " + Path.GetFileName(fullPath) + " • الإصدار " + version + " • " + files.Count + " ملف";
                    _status.Text = "النسخة " + version + " جاهزة. اضغط «رفع وتفعيل للمتصفح» لرفعها إلى الخادم.";
                }
                catch (Exception ex)
                {
                    _webFiles = new List<FileInfo>();
                    _webFolder = null;
                    _webFolderLabel.Text = "النسخة المحددة غير صالحة.";
                    _status.Text = "تعذر قراءة مجلد النسخة: " + ex.Message;
                }
            }

            private static bool IsWebVersionFolder(string path)
            {
                return File.Exists(Path.Combine(path, "index.html")) && File.Exists(Path.Combine(path, "sw.js"));
            }

            // يعرض مجلدات النسخ داخل مكتبة النسخ (أو المجلد نفسه إن كان نسخة واحدة)، الأحدث أولاً
            private void LoadWebLibrary(string libraryPath)
            {
                _loadingWebLibrary = true;
                try
                {
                    var fullPath = Path.GetFullPath(libraryPath);
                    var folders = IsWebVersionFolder(fullPath)
                        ? new List<string> { fullPath }
                        : Directory.GetDirectories(fullPath).Where(IsWebVersionFolder).ToList();
                    var rows = new List<Tuple<int, string, int, long, DateTime>>();
                    foreach (var folder in folders)
                    {
                        var version = 0;
                        try
                        {
                            var match = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(Path.Combine(folder, "sw.js")),
                                @"(?:const|let)\s+VERSION\s*=\s*['""]?(\d+)");
                            if (match.Success) Int32.TryParse(match.Groups[1].Value, out version);
                        }
                        catch { /* نعرضها دون رقم */ }
                        var files = new List<FileInfo>();
                        try { CollectWebFiles(folder, folder, files); } catch { }
                        rows.Add(Tuple.Create(version, folder, files.Count, files.Sum(f => f.Length),
                            files.Count == 0 ? Directory.GetLastWriteTime(folder) : files.Max(f => f.LastWriteTime)));
                    }
                    _localWebFiles.Rows.Clear();
                    foreach (var item in rows.OrderByDescending(r => r.Item1))
                    {
                        var size = item.Item4 >= 1024 * 1024 ? (item.Item4 / (1024d * 1024d)).ToString("0.0") + " MB" : (item.Item4 / 1024d).ToString("0") + " KB";
                        var row = _localWebFiles.Rows.Add(Path.GetFileName(item.Item2), item.Item1 > 0 ? item.Item1.ToString() : "؟",
                            item.Item3, size, item.Item5.ToString("yyyy-MM-dd HH:mm"));
                        _localWebFiles.Rows[row].Tag = item.Item2;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(SettingsFilePath("web-folder.txt")));
                    File.WriteAllText(SettingsFilePath("web-folder.txt"), fullPath);
                    _webFiles = new List<FileInfo>();
                    _webFolder = null;
                    if (_localWebFiles.Rows.Count == 0)
                    {
                        _webFolderLabel.Text = "لا توجد نسخ في: " + fullPath;
                        _status.Text = "المجلد لا يحتوي مجلدات نسخ فيها index.html وsw.js.";
                        return;
                    }
                    _localWebFiles.ClearSelection();
                    _localWebFiles.Rows[0].Selected = true;
                }
                catch (Exception ex)
                {
                    _localWebFiles.Rows.Clear();
                    _webFiles = new List<FileInfo>();
                    _webFolder = null;
                    _webFolderLabel.Text = "مجلد النسخ غير صالح.";
                    _status.Text = "تعذر قراءة مجلد النسخ: " + ex.Message;
                    return;
                }
                finally { _loadingWebLibrary = false; }
                LoadWebFolder(Convert.ToString(_localWebFiles.Rows[0].Tag));
            }

            private void LoadApkFolder(string folderPath)
            {
                try
                {
                    var fullPath = Path.GetFullPath(folderPath);
                    var files = Directory.GetFiles(fullPath, "*.apk", SearchOption.TopDirectoryOnly)
                        .Select(path => new FileInfo(path))
                        .OrderByDescending(file => file.LastWriteTime)
                        .ToList();
                    _localApks.Rows.Clear();
                    foreach (var file in files)
                    {
                        var size = file.Length >= 1024 * 1024
                            ? (file.Length / (1024d * 1024d)).ToString("0.0") + " MB"
                            : (file.Length / 1024d).ToString("0") + " KB";
                        var rowIndex = _localApks.Rows.Add(file.Name, size, file.LastWriteTime.ToString("yyyy-MM-dd HH:mm"));
                        _localApks.Rows[rowIndex].Tag = file.FullName;
                    }
                    _apkFolder = fullPath;
                    _apkFolderLabel.Text = "المجلد: " + fullPath;
                    _status.Text = files.Count == 0
                        ? "لا توجد ملفات APK في هذا المجلد."
                        : "عُثر على " + files.Count + " ملف APK. اختر واحدًا ثم اضغط رفع APK المحدد.";
                    Directory.CreateDirectory(Path.GetDirectoryName(SettingsFilePath("apk-folder.txt")));
                    File.WriteAllText(SettingsFilePath("apk-folder.txt"), fullPath);
                }
                catch (Exception ex)
                {
                    _status.Text = "تعذر قراءة مجلد APK: " + ex.Message;
                }
            }

            private string GetCurrentWebVersion()
            {
                if (String.IsNullOrEmpty(_root)) return "غير معروف";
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

            private async Task UploadWebUpdateAsync()
            {
                if (String.IsNullOrWhiteSpace(_webFolder) || !Directory.Exists(_webFolder) || _webFiles.Count == 0)
                {
                    _status.Text = "اختر مجلد النسخ، ثم حدّد النسخة من الجدول.";
                    return;
                }
                var files = new List<FileInfo>();
                foreach (var webFile in _webFiles)
                {
                    if (!File.Exists(webFile.FullName))
                    {
                        _status.Text = "أحد ملفات النسخة المحددة لم يعد موجوداً؛ حدّد النسخة من جديد.";
                        return;
                    }
                    files.Add(new FileInfo(webFile.FullName));
                }
                var sw = File.ReadAllText(Path.Combine(_webFolder, "sw.js"));
                var versionMatch = System.Text.RegularExpressions.Regex.Match(sw, @"(?:const|let)\s+VERSION\s*=\s*['""]?(\d+)");
                if (!versionMatch.Success) { _status.Text = "تعذر قراءة رقم الإصدار من sw.js."; return; }
                var version = Int32.Parse(versionMatch.Groups[1].Value);
                var totalBytes = files.Sum(file => file.Length);
                if (files.Count > 800 || totalBytes > 180L * 1024 * 1024 || files.Any(file => file.Length > 32L * 1024 * 1024))
                {
                    _status.Text = "تجاوزت نسخة الويب الحد: 800 ملف، 32 MB للملف، و180 MB للمجموع.";
                    return;
                }
                var releaseName = Prompt("اسم إصدار المتصفح", "Web " + version);
                if (releaseName == null) return;
                var notes = Prompt("ملاحظات الإصدار (اختياري)", "") ?? "";
                var password = PromptPassword("كلمة مرور لوحة إدارة الخادم لرفع نسخة الويب", 8);
                if (password == null) return;

                string uploadId = null;
                string uploadToken = null;
                var cancelUpload = false;
                try
                {
                    _status.Text = "جارٍ تسجيل الدخول إلى الخادم المحلي…";
                    var port = Int32.Parse(GetSavedPort("http-port.txt", 8081));
                    using (var client = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:" + port + "/"), Timeout = TimeSpan.FromMinutes(10) })
                    {
                        var serializer = new JavaScriptSerializer();
                        using (var login = await client.PostAsync("admin/api/login", new StringContent(
                            serializer.Serialize(new Dictionary<string, object> { { "password", password } }), Encoding.UTF8, "application/json")))
                        {
                            password = null;
                            var loginText = await login.Content.ReadAsStringAsync();
                            if (!login.IsSuccessStatusCode) throw new InvalidOperationException("تعذر تسجيل الدخول إلى لوحة الخادم.");
                            var loginData = serializer.DeserializeObject(loginText) as Dictionary<string, object>;
                            var token = loginData != null && loginData.ContainsKey("token") ? Convert.ToString(loginData["token"]) : "";
                            if (String.IsNullOrWhiteSpace(token)) throw new InvalidOperationException("لم يُرجع الخادم رمز دخول.");
                            uploadToken = token;
                            client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                        }

                        var startBody = serializer.Serialize(new Dictionary<string, object>
                        {
                            { "version", version }, { "fileCount", files.Count }, { "totalBytes", totalBytes },
                            { "releaseName", releaseName.Trim() }, { "notes", notes }
                        });
                        using (var start = await client.PostAsync("admin/api/web-updates/start", new StringContent(startBody, Encoding.UTF8, "application/json")))
                        {
                            var startText = await start.Content.ReadAsStringAsync();
                            if (!start.IsSuccessStatusCode)
                            {
                                var startError = serializer.DeserializeObject(startText) as Dictionary<string, object>;
                                throw new InvalidOperationException(startError != null && startError.ContainsKey("error") ? Convert.ToString(startError["error"]) : "تعذر بدء رفع نسخة الويب.");
                            }
                            var startData = serializer.DeserializeObject(startText) as Dictionary<string, object>;
                            uploadId = startData != null && startData.ContainsKey("uploadId") ? Convert.ToString(startData["uploadId"]) : null;
                            if (String.IsNullOrWhiteSpace(uploadId)) throw new InvalidOperationException("لم يُرجع الخادم معرّف الرفع.");
                        }

                        for (var index = 0; index < files.Count; index++)
                        {
                            var file = files[index];
                            var relative = WebRelativePath(_webFolder, file.FullName);
                            _status.Text = "جارٍ رفع ملفات المتصفح… " + (index + 1) + " / " + files.Count + " — " + relative;
                            using (var stream = File.OpenRead(file.FullName))
                            using (var content = new StreamContent(stream, 64 * 1024))
                            using (var request = new HttpRequestMessage(HttpMethod.Put, "admin/api/web-updates/" + uploadId + "/file"))
                            {
                                content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
                                content.Headers.ContentLength = file.Length;
                                request.Content = content;
                                request.Headers.Add("X-Aqli-Web-Path", Convert.ToBase64String(Encoding.UTF8.GetBytes(relative)));
                                using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead))
                                {
                                    if (!response.IsSuccessStatusCode)
                                    {
                                        var text = await response.Content.ReadAsStringAsync();
                                        var data = serializer.DeserializeObject(text) as Dictionary<string, object>;
                                        throw new InvalidOperationException(data != null && data.ContainsKey("error") ? Convert.ToString(data["error"]) : "فشل رفع الملف " + relative);
                                    }
                                }
                            }
                        }

                        var activateBody = serializer.Serialize(new Dictionary<string, object> { { "releaseName", releaseName.Trim() }, { "notes", notes } });
                        using (var activate = await client.PostAsync("admin/api/web-updates/" + uploadId + "/activate", new StringContent(activateBody, Encoding.UTF8, "application/json")))
                        {
                            var text = await activate.Content.ReadAsStringAsync();
                            if (!activate.IsSuccessStatusCode)
                            {
                                var data = serializer.DeserializeObject(text) as Dictionary<string, object>;
                                throw new InvalidOperationException(data != null && data.ContainsKey("error") ? Convert.ToString(data["error"]) : "تعذر تفعيل نسخة المتصفح.");
                            }
                        }
                        uploadId = null;
                        _status.Text = "تم تفعيل نسخة المتصفح " + version + " على خادم المؤسسة. افتح الموقع أو حدّث الصفحة لتحميلها.";
                    }
                }
                catch (Exception ex)
                {
                    _status.Text = "تعذر رفع نسخة المتصفح: " + ex.Message;
                    cancelUpload = !String.IsNullOrEmpty(uploadId);
                }
                finally { password = null; }
                if (cancelUpload && !String.IsNullOrEmpty(uploadToken))
                {
                    try
                    {
                        var port = Int32.Parse(GetSavedPort("http-port.txt", 8081));
                        using (var cleanup = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:" + port + "/"), Timeout = TimeSpan.FromSeconds(5) })
                        {
                            cleanup.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", uploadToken);
                            using (var cancel = await cleanup.DeleteAsync("admin/api/web-updates/" + uploadId + "/cancel")) { }
                        }
                    }
                    catch { /* يظل الملف المرحلي غير نشط، ولا يؤثر في النسخة الحالية */ }
                }
            }

            private async Task UploadApkAsync()
            {
                if (_localApks.SelectedRows.Count == 0)
                {
                    _status.Text = "اختر مجلد APK، ثم حدّد ملفًا من قائمة الملفات.";
                    return;
                }
                var selectedPath = Convert.ToString(_localApks.SelectedRows[0].Tag);
                if (String.IsNullOrWhiteSpace(selectedPath) || !File.Exists(selectedPath))
                {
                    _status.Text = "ملف APK المحدد غير موجود. اختر المجلد من جديد.";
                    return;
                }
                var file = new FileInfo(selectedPath);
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

            // اتصال بلوحة الخادم المحلية. تُطلب كلمة المرور مرة واحدة ويُحفظ الرمز طوال فتح الصفحة
            private async Task<HttpClient> AdminClientAsync(string purpose)
            {
                var port = Int32.Parse(GetSavedPort("http-port.txt", 8081));
                var client = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:" + port + "/"), Timeout = TimeSpan.FromSeconds(30) };
                if (String.IsNullOrEmpty(_adminToken))
                {
                    var password = PromptPassword(purpose, 8);
                    if (password == null) { client.Dispose(); return null; }
                    var serializer = new JavaScriptSerializer();
                    try
                    {
                        using (var login = await client.PostAsync("admin/api/login", new StringContent(
                            serializer.Serialize(new Dictionary<string, object> { { "password", password } }), Encoding.UTF8, "application/json")))
                        {
                            password = null;
                            var loginText = await login.Content.ReadAsStringAsync();
                            if (!login.IsSuccessStatusCode) throw new InvalidOperationException("كلمة مرور لوحة الخادم غير صحيحة أو الخادم لا يعمل.");
                            var loginData = serializer.DeserializeObject(loginText) as Dictionary<string, object>;
                            var token = loginData != null && loginData.ContainsKey("token") ? Convert.ToString(loginData["token"]) : "";
                            if (String.IsNullOrWhiteSpace(token)) throw new InvalidOperationException("لم يُرجع الخادم رمز دخول.");
                            _adminToken = token;
                        }
                    }
                    catch { client.Dispose(); throw; }
                    finally { password = null; }
                }
                client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _adminToken);
                return client;
            }

            private async Task LoadWebReleasesAsync()
            {
                _status.Text = "جارٍ تحميل نسخ المتصفح المحفوظة على الخادم...";
                try
                {
                    using (var client = await AdminClientAsync("كلمة مرور لوحة إدارة الخادم لعرض نسخ المتصفح"))
                    {
                        if (client == null) { _status.Text = "أُلغي التحميل."; return; }
                        using (var response = await client.GetAsync("admin/api/web-updates"))
                        {
                            var text = await response.Content.ReadAsStringAsync();
                            if (response.StatusCode == HttpStatusCode.Unauthorized)
                            {
                                _adminToken = null;
                                throw new InvalidOperationException("انتهت جلسة لوحة الخادم؛ اضغط «تحديث القائمة» وأدخل كلمة المرور.");
                            }
                            if (!response.IsSuccessStatusCode) throw new InvalidOperationException("فشل الطلب (" + (int)response.StatusCode + ").");
                            var data = new JavaScriptSerializer().DeserializeObject(text) as Dictionary<string, object>;
                            var active = data != null && data.ContainsKey("active") ? data["active"] as Dictionary<string, object> : null;
                            var activeId = active != null && active.ContainsKey("id") ? Convert.ToString(active["id"]) : "";
                            var releases = data != null && data.ContainsKey("releases") ? data["releases"] as IEnumerable : null;
                            _webReleases.Rows.Clear();
                            if (releases != null)
                            {
                                foreach (var item in releases)
                                {
                                    var release = item as Dictionary<string, object>;
                                    if (release == null) continue;
                                    var id = Convert.ToString(release.ContainsKey("id") ? release["id"] : "");
                                    var available = release.ContainsKey("available") && Convert.ToBoolean(release["available"]);
                                    var state = id == activeId ? "تعمل الآن" : available ? "محفوظة" : "حُذفت ملفاتها";
                                    var uploadedAt = release.ContainsKey("uploadedAt") ? Convert.ToInt64(release["uploadedAt"]) : 0;
                                    var bytes = release.ContainsKey("size") ? Convert.ToInt64(release["size"]) : 0;
                                    var row = _webReleases.Rows.Add(state,
                                        Convert.ToString(release.ContainsKey("version") ? release["version"] : ""),
                                        Convert.ToString(release.ContainsKey("releaseName") ? release["releaseName"] : ""),
                                        uploadedAt > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(uploadedAt).LocalDateTime.ToString("yyyy-MM-dd HH:mm") : "",
                                        bytes >= 1024 * 1024 ? (bytes / (1024d * 1024d)).ToString("0.0") + " MB" : (bytes / 1024d).ToString("0") + " KB");
                                    _webReleases.Rows[row].Tag = release;
                                    if (id == activeId) _webReleases.Rows[row].DefaultCellStyle.ForeColor = Color.FromArgb(106, 220, 174);
                                    else if (!available) _webReleases.Rows[row].DefaultCellStyle.ForeColor = Color.Gray;
                                }
                            }
                            _status.Text = _webReleases.Rows.Count == 0
                                ? "لا توجد نسخ متصفح محفوظة على الخادم بعد. ارفع نسخة من تبويب «نسخة المتصفح»."
                                : "اختر نسخة ثم اضغط «تشغيل النسخة المحددة». يحتفظ الخادم بملفات أحدث 5 نسخ، والنسخة العاملة لا تُحذف.";
                        }
                    }
                }
                catch (Exception ex) { _status.Text = "تعذّر تحميل نسخ المتصفح: " + ex.Message; }
            }

            private async Task UseWebReleaseAsync()
            {
                var release = _webReleases.SelectedRows.Count == 0 ? null : _webReleases.SelectedRows[0].Tag as Dictionary<string, object>;
                if (release == null) { _status.Text = "اضغط «تحديث القائمة» ثم اختر نسخة."; return; }
                var id = Convert.ToString(release.ContainsKey("id") ? release["id"] : "");
                var version = Convert.ToString(release.ContainsKey("version") ? release["version"] : "");
                if (!(release.ContainsKey("available") && Convert.ToBoolean(release["available"])))
                {
                    _status.Text = "ملفات الإصدار " + version + " لم تعد على الخادم؛ ارفعها من جديد من تبويب «نسخة المتصفح».";
                    return;
                }
                if (Convert.ToString(_webReleases.SelectedRows[0].Cells[0].Value) == "تعمل الآن")
                {
                    _status.Text = "الإصدار " + version + " هو الذي يعمل الآن.";
                    return;
                }
                if (MessageBox.Show(this,
                    "تشغيل نسخة المتصفح " + version + " على خادم المؤسسة؟" + Environment.NewLine + Environment.NewLine +
                    "ستعرضها المتصفحات بعد تحديث الصفحة. تطبيق Android لا يقبل نسخة أقدم من المثبتة عليه، فإن كانت أقدم يبقى على نسخته الحالية.",
                    "تشغيل نسخة المتصفح", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return;
                try
                {
                    using (var client = await AdminClientAsync("كلمة مرور لوحة إدارة الخادم لتشغيل نسخة المتصفح"))
                    {
                        if (client == null) { _status.Text = "أُلغي التشغيل."; return; }
                        using (var response = await client.PostAsync("admin/api/web-updates/" + id + "/use",
                            new StringContent("{}", Encoding.UTF8, "application/json")))
                        {
                            var text = await response.Content.ReadAsStringAsync();
                            if (response.StatusCode == HttpStatusCode.Unauthorized)
                            {
                                _adminToken = null;
                                throw new InvalidOperationException("انتهت جلسة لوحة الخادم؛ حاول مجدداً وأدخل كلمة المرور.");
                            }
                            if (!response.IsSuccessStatusCode)
                            {
                                var data = new JavaScriptSerializer().DeserializeObject(text) as Dictionary<string, object>;
                                throw new InvalidOperationException(data != null && data.ContainsKey("error") ? Convert.ToString(data["error"]) : "فشل الطلب (" + (int)response.StatusCode + ").");
                            }
                        }
                    }
                    await LoadWebReleasesAsync();
                    _status.Text = "تعمل الآن نسخة المتصفح " + version + " على خادم المؤسسة. حدّث الصفحة في المتصفح لتحميلها.";
                }
                catch (Exception ex) { _status.Text = "تعذّر تشغيل النسخة: " + ex.Message; }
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
            _ipAssignmentMode = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
            _ipAssignmentMode.Items.AddRange(new object[] { "DHCP (تلقائي)", "Static (ثابت)" });
            _staticIpAddress = new TextBox { Dock = DockStyle.Fill, TextAlign = HorizontalAlignment.Left };
            _staticSubnetMask = new TextBox { Dock = DockStyle.Fill, TextAlign = HorizontalAlignment.Left };
            _staticGateway = new TextBox { Dock = DockStyle.Fill, TextAlign = HorizontalAlignment.Left };
            _staticDnsServers = new TextBox { Dock = DockStyle.Fill, TextAlign = HorizontalAlignment.Left };
            _networkApplyStatus = new Label
            {
                AutoSize = true,
                Width = 560,
                Height = 36,
                TextAlign = ContentAlignment.MiddleRight
            };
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
            _ipAssignmentMode.SelectedIndexChanged += (s, e) => UpdateAddressModeInputs();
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
                MinimumSize = new Size(900, 740),
                Size = new Size(960, 820),
                RightToLeft = RightToLeft.Yes,
                RightToLeftLayout = true,
                Font = Font,
                TopLevel = false,
                FormBorderStyle = FormBorderStyle.None,
                Dock = DockStyle.Fill,
                ShowInTaskbar = false
            };
            var tabs = new TabControl { Dock = DockStyle.Fill };
            tabs.TabPages.Add(BuildNetworkConnectionTab());
            tabs.TabPages.Add(BuildNetworkSettingsTab(adapterPicker));
            dialog.Controls.Add(tabs);
            ApplyWindowsTheme(dialog);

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
                RowCount = 11
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 96));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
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
                Text = "اختر بطاقة الشبكة وطريقة إسناد IPv4. لا يتغير إعداد Windows إلا عند الضغط على تطبيق.",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight
            };
            var note = new Label
            {
                Text = "DHCP هو الخيار الموصى به مع حجز العنوان في الراوتر. Static يغيّر إعداد Windows وقد يقطع الاتصال؛ تأكد من العنوان والقناع والبوابة وDNS قبل التطبيق.",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = Color.DimGray
            };
            var applyPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false
            };
            var applyNetworkSettings = new Button { Text = "تطبيق إعداد IPv4", Width = 160, Height = 36 };
            applyNetworkSettings.Click += async (s, e) => await ApplyNetworkConfigurationAsync();
            applyPanel.Controls.Add(applyNetworkSettings);
            applyPanel.Controls.Add(_networkApplyStatus);
            layout.Controls.Add(intro, 0, 0);
            layout.Controls.Add(LabeledInput("بطاقة الشبكة", adapterPicker), 0, 1);
            layout.Controls.Add(_networkDetails, 0, 2);
            layout.Controls.Add(LabeledInput("إسناد IPv4", _ipAssignmentMode), 0, 3);
            layout.Controls.Add(BuildStaticNetworkSettingsPanel(), 0, 4);
            layout.Controls.Add(applyPanel, 0, 5);
            layout.Controls.Add(addressField, 0, 6);
            layout.Controls.Add(macField, 0, 7);
            layout.Controls.Add(dnsField, 0, 8);
            layout.Controls.Add(portsField, 0, 9);
            layout.Controls.Add(note, 0, 10);
            tab.Controls.Add(layout);
            return tab;
        }

        private Control BuildStaticNetworkSettingsPanel()
        {
            var panel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 2,
                RightToLeft = RightToLeft.Yes,
                Padding = new Padding(0, 2, 0, 2)
            };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            panel.Controls.Add(CompactNetworkInput("IPv4 ثابت", _staticIpAddress), 0, 0);
            panel.Controls.Add(CompactNetworkInput("قناع الشبكة", _staticSubnetMask), 1, 0);
            panel.Controls.Add(CompactNetworkInput("البوابة", _staticGateway), 0, 1);
            panel.Controls.Add(CompactNetworkInput("DNS (فاصلة)", _staticDnsServers), 1, 1);
            return panel;
        }

        private static Control CompactNetworkInput(string caption, Control input)
        {
            var panel = new Panel { Dock = DockStyle.Fill, RightToLeft = RightToLeft.Yes };
            var label = new Label
            {
                Text = caption,
                Dock = DockStyle.Right,
                Width = 112,
                TextAlign = ContentAlignment.MiddleRight
            };
            panel.Controls.Add(input);
            panel.Controls.Add(label);
            return panel;
        }

        private void UpdateAddressModeInputs()
        {
            if (_ipAssignmentMode == null || _staticIpAddress == null) return;
            var staticMode = _ipAssignmentMode.SelectedIndex == 1;
            _staticIpAddress.Enabled = staticMode;
            _staticSubnetMask.Enabled = staticMode;
            _staticGateway.Enabled = staticMode;
            _staticDnsServers.Enabled = staticMode;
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
            ShowEmbeddedPage(_networkSettingsDialog, "إعدادات الشبكة", null);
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
                if (adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    adapter.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                    continue;
                // البطاقات غير المتصلة تظهر أيضاً (Ethernet وWi-Fi فقط) ليمكن إعادتها إلى DHCP
                if (adapter.OperationalStatus != OperationalStatus.Up &&
                    adapter.NetworkInterfaceType != NetworkInterfaceType.Ethernet &&
                    adapter.NetworkInterfaceType != NetworkInterfaceType.Wireless80211)
                    continue;

                var option = new NetworkAdapterOption(adapter);
                _networkAdapter.Items.Add(option);
                if (preferredAdapterId == adapter.Id)
                    _networkAdapter.SelectedItem = option;
                if (defaultAdapter == null && adapter.OperationalStatus == OperationalStatus.Up &&
                    adapter.GetIPProperties().GatewayAddresses.Count > 0)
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
            _networkDetails.Text = "اختر بطاقة شبكة متصلة لعرض إعداداتها.";
            _selectedAdapterUsesDhcp = false;
            _selectedAdapterIndex = -1;
            if (option == null)
            {
                _selectedAdapterId = null;
                _ipAssignmentMode.SelectedIndex = -1;
                _staticIpAddress.Clear();
                _staticSubnetMask.Clear();
                _staticGateway.Clear();
                _staticDnsServers.Clear();
                return;
            }

            var adapter = option.Adapter;
            _selectedAdapterId = adapter.Id;
            var properties = adapter.GetIPProperties();
            IPv4InterfaceProperties ipv4 = null;
            try { ipv4 = properties.GetIPv4Properties(); }
            catch (NetworkInformationException) { /* بطاقة بلا IPv4 مفعّل */ }
            _selectedAdapterIndex = ipv4 == null ? -1 : ipv4.Index;
            _selectedAdapterUsesDhcp = ipv4 == null || ipv4.IsDhcpEnabled;
            _ipAssignmentMode.SelectedIndex = _selectedAdapterUsesDhcp ? 0 : 1;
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
            var selectedAddress = "";
            foreach (var address in properties.UnicastAddresses)
                if (address.Address.AddressFamily == AddressFamily.InterNetwork &&
                    !IPAddress.IsLoopback(address.Address) &&
                    !address.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                {
                    mask = address.IPv4Mask.ToString();
                    selectedAddress = address.Address.ToString();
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
            _staticIpAddress.Text = selectedAddress;
            _staticSubnetMask.Text = mask;
            _staticGateway.Text = gateways.Count == 0 ? "" : gateways[0];
            _staticDnsServers.Text = String.Join(", ", dnsServers);
            _networkDetails.Text = "DHCP: " + (_selectedAdapterUsesDhcp ? "مفعّل" : "غير مفعّل") +
                "    القناع: " + (String.IsNullOrEmpty(mask) ? "غير متاح" : mask) +
                "    البوابة: " + (gateways.Count == 0 ? "غير متاحة" : String.Join(", ", gateways)) +
                "    DNS: " + (dnsServers.Count == 0 ? "غير متاح" : String.Join(", ", dnsServers));
        }

        private async Task ApplyNetworkConfigurationAsync()
        {
            if (_selectedAdapterIndex < 1 || _networkAdapter.SelectedItem == null ||
                _ipAssignmentMode.SelectedIndex < 0)
            {
                MessageBox.Show(_networkSettingsDialog, "اختر بطاقة شبكة صالحة أولاً.",
                    "إعداد الشبكة", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var useDhcp = _ipAssignmentMode.SelectedIndex == 0;
            IPAddress address = null, mask = null, gateway = null;
            var dnsServers = new List<IPAddress>();
            var prefixLength = 0;
            if (!useDhcp)
            {
                if (!TryParseIPv4(_staticIpAddress.Text, out address) ||
                    !TryParseIPv4(_staticSubnetMask.Text, out mask) ||
                    !TryGetPrefixLength(mask, out prefixLength) ||
                    !TryParseIPv4(_staticGateway.Text, out gateway))
                {
                    MessageBox.Show(_networkSettingsDialog,
                        "أدخل IPv4 وقناع شبكة صحيحين (بين /1 و/30) وبوابة IPv4.",
                        "إعداد Static غير صالح", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (!IsValidStaticHost(address, mask, gateway))
                {
                    MessageBox.Show(_networkSettingsDialog,
                        "يجب أن يكون عنوان الجهاز والبوابة ضمن الشبكة نفسها، وألا يكون أي منهما عنوان الشبكة أو البث.",
                        "إعداد Static غير صالح", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                var dnsParts = _staticDnsServers.Text.Split(
                    new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var part in dnsParts)
                {
                    IPAddress dns;
                    if (!TryParseIPv4(part, out dns) || !IsUsableServerAddress(dns.ToString()))
                    {
                        MessageBox.Show(_networkSettingsDialog, "كل عناوين DNS يجب أن تكون IPv4 صالحة.",
                            "إعداد Static غير صالح", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    if (!dnsServers.Contains(dns)) dnsServers.Add(dns);
                }
                if (dnsServers.Count == 0)
                {
                    MessageBox.Show(_networkSettingsDialog, "أدخل عنوان DNS واحداً على الأقل.",
                        "إعداد Static غير صالح", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }

            var confirmation = useDhcp
                ? "ستُعاد بطاقة الشبكة إلى DHCP، وقد ينقطع الاتصال مؤقتاً. هل تريد المتابعة؟"
                : "سيُغيّر Windows عنوان IPv4 للبطاقة المحددة، وقد ينقطع الإنترنت أو اتصال الإدارة. " +
                  "احجز العنوان في الراوتر أو تأكد أنه خارج نطاق DHCP لتجنب تعارض IP. هل تريد المتابعة؟";
            if (MessageBox.Show(_networkSettingsDialog, confirmation, "تأكيد تغيير إعداد الشبكة",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;

            var scriptPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Set-NetworkAdapter.ps1");
            if (!File.Exists(scriptPath))
            {
                MessageBox.Show(_networkSettingsDialog, "ملف إعداد بطاقة الشبكة غير موجود: " + scriptPath,
                    "إعداد الشبكة", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            var resultPath = Path.Combine(Path.GetTempPath(), "AqliNetwork-" + Guid.NewGuid().ToString("N") + ".txt");
            string resultMessage = null;
            var arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + scriptPath +
                "\" -InterfaceIndex " + _selectedAdapterIndex + " -Mode " + (useDhcp ? "Dhcp" : "Static") +
                " -ResultFile \"" + resultPath + "\"";
            if (!useDhcp)
            {
                arguments += " -IPv4Address " + address + " -SubnetMask " + mask +
                    " -PrefixLength " + prefixLength + " -Gateway " + gateway +
                    " -DnsServers \"" + String.Join(",", dnsServers) + "\"";
            }

            try
            {
                _networkApplyStatus.Text = "يطلب موافقة مسؤول Windows...";
                using (var process = Process.Start(new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = arguments,
                    WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory,
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden
                }))
                {
                    if (process == null) throw new InvalidOperationException("تعذر بدء أداة إعداد الشبكة.");
                    await Task.Run(() => process.WaitForExit());
                    var result = File.Exists(resultPath) ? File.ReadAllText(resultPath).Trim() : "";
                    if (process.ExitCode != 0)
                        throw new InvalidOperationException(String.IsNullOrEmpty(result)
                            ? "فشل تطبيق إعداد الشبكة. رمز الخروج: " + process.ExitCode
                            : result);
                    resultMessage = result.StartsWith("OK:", StringComparison.Ordinal) ? result.Substring(3).Trim() : null;
                }

                await Task.Delay(1500);
                RefreshNetworkAdapters();
                _networkApplyStatus.Text = resultMessage ?? (useDhcp
                    ? "تم تفعيل DHCP وتحديث عرض البطاقة."
                    : "تم تطبيق إعداد Static على بطاقة Windows.");
            }
            catch (Exception ex)
            {
                var message = ex is System.ComponentModel.Win32Exception &&
                    ((System.ComponentModel.Win32Exception)ex).NativeErrorCode == 1223
                    ? "أُلغي طلب صلاحية مسؤول؛ لم يُغيّر التطبيق إعداد الشبكة."
                    : ex.Message;
                _networkApplyStatus.Text = "تعذر تطبيق إعداد الشبكة.";
                MessageBox.Show(_networkSettingsDialog, message, "تعذر تطبيق إعداد الشبكة",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (File.Exists(resultPath)) File.Delete(resultPath);
            }
        }

        private static bool TryParseIPv4(string text, out IPAddress address)
        {
            address = null;
            var value = (text ?? "").Trim();
            return IPAddress.TryParse(value, out address) &&
                address.AddressFamily == AddressFamily.InterNetwork &&
                String.Equals(address.ToString(), value, StringComparison.Ordinal);
        }

        private static bool TryGetPrefixLength(IPAddress mask, out int prefixLength)
        {
            prefixLength = 0;
            var sawZero = false;
            foreach (var value in mask.GetAddressBytes())
            {
                for (var bit = 7; bit >= 0; bit--)
                {
                    var set = (value & (1 << bit)) != 0;
                    if (set && sawZero) return false;
                    if (set) prefixLength++;
                    else sawZero = true;
                }
            }
            return prefixLength >= 1 && prefixLength <= 30;
        }

        private static uint ToIPv4Number(IPAddress address)
        {
            var bytes = address.GetAddressBytes();
            return ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) |
                ((uint)bytes[2] << 8) | bytes[3];
        }

        private static bool IsValidStaticHost(IPAddress address, IPAddress mask, IPAddress gateway)
        {
            var maskNumber = ToIPv4Number(mask);
            var addressNumber = ToIPv4Number(address);
            var gatewayNumber = ToIPv4Number(gateway);
            var network = addressNumber & maskNumber;
            var broadcast = network | ~maskNumber;
            return addressNumber != network && addressNumber != broadcast &&
                gatewayNumber != network && gatewayNumber != broadcast &&
                addressNumber != gatewayNumber && (gatewayNumber & maskNumber) == network &&
                IsUsableServerAddress(address.ToString()) && IsUsableServerAddress(gateway.ToString());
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
            IPAddress address;
            if (!IPAddress.TryParse(serverAddress, out address) ||
                address.AddressFamily != AddressFamily.InterNetwork ||
                IPAddress.IsLoopback(address) ||
                address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
            {
                MessageBox.Show("اختر بطاقة تعرض عنوان IPv4 صالحاً؛ وإذا كانت على DHCP فاحجز العنوان الحالي في الراوتر.",
                    "عنوان الخادم غير صالح", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            var firstOctet = address.GetAddressBytes()[0];
            if (address.Equals(IPAddress.Any) || firstOctet == 0 || firstOctet >= 224 ||
                !IsUsableServerAddress(address.ToString()))
            {
                MessageBox.Show("بطاقة الشبكة لا تعرض عنوان IPv4 صالحاً. طبّق إعداد DHCP أو Static صالحاً ثم حدّث بيانات الشبكة.",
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
            var root = ResolveProjectRoot(_networkSettingsDialog);
            if (root == null) return;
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
                "سيتحقق الإعداد من شهادة HTTPS الحالية. إذا لم تطابق عنوان الخادم أو اسم DNS فسيسألك قبل إعادة إصدارها، ولن يستبدلها دون موافقتك. لن يُنقل ملف PFX أو مفتاح خاص.",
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

                // مسار ينتهي بـ \ (جذر قرص) يفسد علامة الاقتباس التالية في سطر الأوامر، فنضاعف الشرطة
                var rootArgument = root.EndsWith("\\", StringComparison.Ordinal) ? root + "\\" : root;
                var arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + scriptPath +
                    "\" -FromApp -Root \"" + rootArgument + "\" -ServerAddress \"" + address + "\" -AdapterMac \"" +
                    _serverMacAddress.Text.Trim() + "\" -DnsName \"" + dnsName +
                    "\" -HttpPort " + httpPort + " -HttpsPort " + httpsPort;
                _loginStatus.Text = "جارٍ إعداد الخادم والتحقق من شهادة HTTPS...";
                if (_networkSettingsDialog != null) _networkSettingsDialog.UseWaitCursor = true;

                // المحاولة الأولى لا تسمح بإعادة إصدار الشهادة؛ إن احتاجها السكربت يتوقف (رمز 3) ونسأل المدير
                var run = await RunInstallScriptAsync(arguments, pfxPassword, dataPath, adminPassword, false);
                if (run.Item1 == ReissueRequiredExitCode)
                {
                    if (_networkSettingsDialog != null) _networkSettingsDialog.UseWaitCursor = false;
                    var question = "الشهادة الحالية لا تصلح لهذا الإعداد:" + Environment.NewLine + run.Item2 +
                        Environment.NewLine + Environment.NewLine +
                        "إعادة الإصدار تنشئ شهادة وملف CA جديدين، ويجب تثبيت ملف CA الجديد على كل الهواتف. " +
                        "ستُحفظ نسخة من الشهادة الحالية في server\\certs\\backup-<التاريخ> قبل الاستبدال." +
                        Environment.NewLine + Environment.NewLine +
                        "إن كان عنوان IP قد تغيّر بعد الفورمات، فالأفضل إعادة الكمبيوتر إلى العنوان السابق بدل إعادة الإصدار." +
                        Environment.NewLine + "هل تريد إعادة إصدار الشهادة؟";
                    if (MessageBox.Show(_networkSettingsDialog, question, "الشهادة تحتاج إعادة إصدار",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    {
                        _loginStatus.Text = "أُلغي إعداد الخادم؛ الشهادة الحالية لم تتغير.";
                        return;
                    }
                    if (_networkSettingsDialog != null) _networkSettingsDialog.UseWaitCursor = true;
                    _loginStatus.Text = "جارٍ إعادة إصدار شهادة HTTPS وإكمال الإعداد...";
                    run = await RunInstallScriptAsync(arguments, pfxPassword, dataPath, adminPassword, true);
                }
                pfxPassword = null;
                adminPassword = null;
                var output = run.Item2;
                var error = run.Item3;
                if (run.Item1 != 0)
                {
                    var details = String.IsNullOrWhiteSpace(error) ? output : error;
                    throw new InvalidOperationException(String.IsNullOrWhiteSpace(details)
                        ? "فشل إعداد الخادم دون إرجاع تفاصيل."
                        : details.Trim());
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

        // يطابق exit 3 في Install-ServerTask.ps1 عندما تحتاج الشهادة إعادة إصدار ولم يوافق المدير بعد
        private const int ReissueRequiredExitCode = 3;
        private const string ReissueMarker = "AQLI_REISSUE_REQUIRED:";

        // يشغّل سكربت الإعداد ويمرّر الأسرار عبر stdin فقط. يُرجع (رمز الخروج، المخرجات، الأخطاء)؛
        // عند الرمز 3 تكون المخرجات سبب الحاجة إلى إعادة إصدار الشهادة.
        private async Task<Tuple<int, string, string>> RunInstallScriptAsync(string arguments,
            string pfxPassword, string dataPath, string adminPassword, bool confirmReissue)
        {
            var input = new Dictionary<string, object>
            {
                { "pfxPassword", pfxPassword },
                { "dataPath", dataPath },
                { "adminPassword", adminPassword },
                { "confirmReissue", confirmReissue }
            };
            var inputJson = Convert.ToBase64String(Encoding.UTF8.GetBytes(_json.Serialize(input)));
            input.Clear();
            var processInfo = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = arguments,
                WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            using (var process = new Process { StartInfo = processInfo })
            {
                process.Start();
                var outputTask = process.StandardOutput.ReadToEndAsync();
                var errorTask = process.StandardError.ReadToEndAsync();
                process.StandardInput.WriteLine(inputJson);
                process.StandardInput.Close();
                inputJson = null;
                await Task.Run(() => process.WaitForExit());
                var output = await outputTask;
                var error = await errorTask;
                if (process.ExitCode == ReissueRequiredExitCode)
                {
                    var reasons = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                        .Where(line => line.StartsWith(ReissueMarker, StringComparison.Ordinal))
                        .Select(line => line.Substring(ReissueMarker.Length).Trim())
                        .ToArray();
                    // رمز 3 دون العلامة يعني خطأً آخر، فلا نعامله كطلب إعادة إصدار
                    if (reasons.Length > 0)
                        return Tuple.Create(ReissueRequiredExitCode, String.Join(Environment.NewLine, reasons), error);
                    return Tuple.Create(1, output, error);
                }
                return Tuple.Create(process.ExitCode, output, error);
            }
        }

        private static string FindProjectRoot()
        {
            var savedPath = SettingsFilePath("project-root.txt");
            if (File.Exists(savedPath))
            {
                var savedRoot = File.ReadAllText(savedPath).Trim();
                if (IsProjectRoot(savedRoot)) return Path.GetFullPath(savedRoot);
            }

            foreach (var startPath in new[] { AppDomain.CurrentDomain.BaseDirectory, Environment.CurrentDirectory })
            {
                var candidate = new DirectoryInfo(startPath);
                while (candidate != null)
                {
                    if (IsProjectRoot(candidate.FullName))
                    {
                        SaveProjectRoot(candidate.FullName);
                        return candidate.FullName;
                    }
                    candidate = candidate.Parent;
                }
            }
            return null;
        }

        private static bool IsProjectRoot(string path)
        {
            return !String.IsNullOrWhiteSpace(path) &&
                File.Exists(Path.Combine(path, "server", "server.js"));
        }

        private static void SaveProjectRoot(string path)
        {
            var settingsPath = SettingsFilePath("project-root.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
            File.WriteAllText(settingsPath, Path.GetFullPath(path));
        }

        private static string ResolveProjectRoot(IWin32Window owner)
        {
            var root = FindProjectRoot();
            if (root != null) return root;
            using (var folder = new FolderBrowserDialog())
            {
                folder.Description = "اختر مجلد مشروع OM الذي يحتوي مجلد server وملف server.js";
                folder.ShowNewFolderButton = false;
                var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (Directory.Exists(documents)) folder.SelectedPath = documents;
                if (folder.ShowDialog(owner) != DialogResult.OK) return null;
                if (!IsProjectRoot(folder.SelectedPath))
                {
                    MessageBox.Show(owner,
                        "المجلد المحدد لا يحتوي server\\server.js. اختر مجلد OM الرئيسي.",
                        "مجلد المشروع غير صالح", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return null;
                }
                root = Path.GetFullPath(folder.SelectedPath);
                SaveProjectRoot(root);
                return root;
            }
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
            ApplyWindowsTheme(this);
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
            _accountRole.Items.AddRange(new object[] { "manager", "head", "assistant", "member", "developer" });
            _accountRole.SelectedIndex = 3;
            AddField(editor, "اسم المستخدم", _accountUsername, 0, 0);
            AddField(editor, "الاسم الظاهر", _accountName, 1, 0);
            AddField(editor, "الكرة / الفرع", _accountNode, 2, 0);
            AddField(editor, "الدور", _accountRole, 3, 0);
            var create = new Button { Text = "إنشاء حساب ورمز ربط", Dock = DockStyle.Fill };
            create.Click += async (s, e) => await CreateAccountAsync();
            var update = new Button { Text = "حفظ دور الحساب المحدد", Dock = DockStyle.Fill };
            update.Click += async (s, e) => await UpdateAccountAsync();
            var refresh = new Button { Text = "تحديث القائمة", Dock = DockStyle.Fill };
            refresh.Click += async (s, e) => await LoadUsersAsync();
            // رمز الربط دائم ومثبت مع الحساب (A110)؛ يغيّره المسؤول من هنا، وتغييره يفصل أي ربط قديم
            var linkFirebase = new Button { Text = "تغيير رمز الربط", Dock = DockStyle.Fill };
            linkFirebase.Click += async (s, e) => await ChangeLinkCodeAsync();
            _firebaseLinkButton = linkFirebase;
            editor.Controls.Add(create, 0, 2);
            editor.Controls.Add(update, 1, 2);
            editor.Controls.Add(refresh, 2, 2);
            editor.Controls.Add(linkFirebase, 3, 2);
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
            _usersGrid.Columns.Add("firebase", "Firebase");
            _usersGrid.Columns.Add("code", "رمز الربط");
            _usersGrid.Columns.Add("state", "الحالة");
            _usersGrid.Columns.Add(new DataGridViewButtonColumn { Name = "toggle", HeaderText = "الإجراء", Text = "تفعيل / تعطيل", UseColumnTextForButtonValue = false });
            _usersGrid.SelectionChanged += (s, e) => SelectAccount();
            _usersGrid.CellContentClick += async (s, e) => { if (e.RowIndex >= 0 && _usersGrid.Columns[e.ColumnIndex].Name == "toggle") await ToggleAccountAsync(e.RowIndex); };
            layout.Controls.Add(editor, 0, 0);
            layout.Controls.Add(_usersGrid, 0, 1);
            _accountStatus = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight };
            // إعداد Firebase للتطبيق: يُلصق مرة واحدة هنا، فيأخذه كل جهاز يفتح التطبيق من الخادم
            var firebaseConfig = new Button { Text = "إعداد Firebase للتطبيق", Dock = DockStyle.Fill };
            firebaseConfig.Click += async (s, e) => await ConfigureFirebaseAsync();
            // بريد Gmail لمسؤول القسم: صاحبه وحده يصبح مديراً على الخادم عند دخوله للتطبيق
            var managerEmail = new Button { Text = "بريد المدير", Dock = DockStyle.Fill };
            managerEmail.Click += async (s, e) => await ConfigureManagerEmailAsync();
            var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = new Padding(0) };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200));
            bottom.Controls.Add(_accountStatus, 0, 0);
            bottom.Controls.Add(managerEmail, 1, 0);
            bottom.Controls.Add(firebaseConfig, 2, 0);
            layout.Controls.Add(bottom, 0, 2);
            tab.Controls.Add(layout);
            return tab;
        }

        private async Task ConfigureFirebaseAsync()
        {
            try
            {
                var current = await ApiAsync("/admin/api/firebase-config", HttpMethod.Get, null, true);
                var config = Map(current, "config");
                var project = StringValue(current, "projectId");
                var intro = (config == null
                    ? "لم يُضبط إعداد Firebase على الخادم بعد."
                    : "الإعداد الحالي للمشروع: " + StringValue(config, "projectId")) +
                    Environment.NewLine + "الصق firebaseConfig من وحدة تحكم Firebase (إعدادات المشروع ← تطبيقك على الويب)" +
                    (String.IsNullOrEmpty(project) ? "." : "، ويجب أن يكون للمشروع " + project + ".");
                var text = PromptMultiline("إعداد Firebase للتطبيق", intro);
                if (String.IsNullOrWhiteSpace(text)) return;
                var saved = await ApiAsync("/admin/api/firebase-config", HttpMethod.Post,
                    new Dictionary<string, object> { { "text", text } }, true);
                _accountStatus.Text = "حُفظ إعداد Firebase للمشروع " + StringValue(Map(saved, "config"), "projectId") +
                    ". يظهر الدخول عبر Firebase في التطبيق المفتوح من الخادم.";
            }
            catch (Exception ex) { _accountStatus.Text = ex.Message; }
        }

        private async Task ConfigureManagerEmailAsync()
        {
            try
            {
                var current = await ApiAsync("/admin/api/org-settings", HttpMethod.Get, null, true);
                var text = PromptLine("بريد المدير",
                    "بريد Gmail لمسؤول القسم (أعلى سلطة). صاحب هذا البريد وحده يصبح مديراً على الخادم عند دخوله للتطبيق، دون رمز ربط.",
                    StringValue(current, "managerEmail"));
                if (text == null) return;
                var saved = await ApiAsync("/admin/api/org-settings", HttpMethod.Post,
                    new Dictionary<string, object> { { "managerEmail", text.Trim() } }, true);
                var email = StringValue(saved, "managerEmail");
                _accountStatus.Text = String.IsNullOrEmpty(email) ? "حُذف بريد المدير." : "حُفظ بريد المدير: " + email;
            }
            catch (Exception ex) { _accountStatus.Text = ex.Message; }
        }

        private string PromptLine(string caption, string intro, string value)
        {
            using (var dialog = new Form())
            using (var label = new Label())
            using (var input = new TextBox())
            using (var ok = new Button())
            using (var cancel = new Button())
            {
                dialog.Text = caption;
                dialog.Size = new Size(520, 190);
                dialog.StartPosition = FormStartPosition.CenterParent;
                dialog.RightToLeft = RightToLeft.Yes;
                dialog.RightToLeftLayout = true;
                label.Text = intro;
                label.Dock = DockStyle.Top;
                label.Height = 56;
                input.Text = value ?? "";
                input.RightToLeft = RightToLeft.No;
                input.Dock = DockStyle.Top;
                ok.Text = "حفظ";
                ok.DialogResult = DialogResult.OK;
                cancel.Text = "إلغاء";
                cancel.DialogResult = DialogResult.Cancel;
                var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 42 };
                buttons.Controls.Add(ok);
                buttons.Controls.Add(cancel);
                dialog.Controls.Add(input);
                dialog.Controls.Add(label);
                dialog.Controls.Add(buttons);
                ApplyWindowsTheme(dialog);
                dialog.AcceptButton = ok;
                dialog.CancelButton = cancel;
                return dialog.ShowDialog(this) == DialogResult.OK ? input.Text : null;
            }
        }

        private string PromptMultiline(string caption, string intro)
        {
            using (var dialog = new Form())
            using (var label = new Label())
            using (var input = new TextBox())
            using (var ok = new Button())
            using (var cancel = new Button())
            {
                dialog.Text = caption;
                dialog.Size = new Size(560, 380);
                dialog.StartPosition = FormStartPosition.CenterParent;
                dialog.RightToLeft = RightToLeft.Yes;
                dialog.RightToLeftLayout = true;
                label.Text = intro;
                label.Dock = DockStyle.Top;
                label.Height = 56;
                input.Multiline = true;
                input.ScrollBars = ScrollBars.Vertical;
                input.AcceptsReturn = true;
                input.RightToLeft = RightToLeft.No;
                input.Font = new Font(FontFamily.GenericMonospace, 9f);
                input.Dock = DockStyle.Fill;
                ok.Text = "حفظ";
                ok.DialogResult = DialogResult.OK;
                cancel.Text = "إلغاء";
                cancel.DialogResult = DialogResult.Cancel;
                var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 42 };
                buttons.Controls.Add(ok);
                buttons.Controls.Add(cancel);
                dialog.Controls.Add(input);
                dialog.Controls.Add(label);
                dialog.Controls.Add(buttons);
                ApplyWindowsTheme(dialog);
                dialog.CancelButton = cancel;
                return dialog.ShowDialog(this) == DialogResult.OK ? input.Text : null;
            }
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
                    var state = Truth(user, "linkLocked") ? "مقفل (أنشئ حساباً جديداً)" : Truth(user, "disabled") ? "موقوف" : Truth(user, "active") ? "مفعّل" : "بانتظار الربط";
                    var fails = Convert.ToInt32(StringValue(user, "linkFails") == "" ? "0" : StringValue(user, "linkFails"));
                    var code = StringValue(user, "linkCode") + (fails > 0 ? "  (محاولات خاطئة: " + fails + " من 10)" : "");
                    var row = _usersGrid.Rows.Add(StringValue(user, "username"), StringValue(user, "name"), NodeType(StringValue(user, "role")), StringValue(user, "node"), Truth(user, "firebaseLinked") ? "مرتبط" : "غير مرتبط", code, state,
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

        private async Task UnlinkFirebaseAsync()
        {
            if (_usersGrid.CurrentRow == null) { _accountStatus.Text = "اختر حساباً من القائمة أولاً."; return; }
            var user = _usersGrid.CurrentRow.Tag as Dictionary<string, object>;
            if (user == null) return;
            var username = StringValue(user, "username");
            if (MessageBox.Show(this,
                "سيُفصل الحساب " + username + " عن هوية Firebase الحالية، ولن يستطيع صاحبه الوصول إلى الخادم حتى يُربط من جديد." +
                Environment.NewLine + "تبقى مهامه محفوظة على الخادم. بعد الإلغاء أصدر رمز ربط جديداً." +
                Environment.NewLine + Environment.NewLine + "هل تريد إلغاء الربط؟",
                "إلغاء ربط Firebase", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            try
            {
                await ApiAsync("/admin/api/users/firebase-unlink", HttpMethod.Post,
                    new Dictionary<string, object> { { "username", username } }, true);
                await LoadUsersAsync();
                _accountStatus.Text = "أُلغي ربط Firebase للحساب " + username + ". أصدر رمز ربط جديداً عند الحاجة.";
            }
            catch (Exception ex) { _accountStatus.Text = ex.Message; }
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
                    "رمز الربط الدائم: " + StringValue(result, "code") + Environment.NewLine + Environment.NewLine +
                    "أرسل للمنتسب اسم المستخدم. يسجّل في التطبيق ويختار كلمة مروره، ثم يكتب رمز الربط في الإعدادات ← الشبكة لتبدأ المزامنة." + Environment.NewLine +
                    "الرمز يبقى ظاهراً في قائمة الحسابات، وتغيّره من «تغيير رمز الربط».", "حساب جديد", MessageBoxButtons.OK, MessageBoxIcon.Information);
                await LoadUsersAsync();
            }
            catch (Exception ex) { _accountStatus.Text = ex.Message; }
        }

        private async Task ChangeLinkCodeAsync()
        {
            if (_usersGrid.CurrentRow == null) { _accountStatus.Text = "اختر حساباً من القائمة أولاً."; return; }
            var user = _usersGrid.CurrentRow.Tag as Dictionary<string, object>;
            if (user == null) return;
            var username = StringValue(user, "username");
            var text = PromptLine("تغيير رمز الربط",
                "رمز جديد للحساب " + username + " (6 إلى 16 حرفاً إنجليزياً أو رقماً)، أو اتركه فارغاً لرمز عشوائي." +
                (Truth(user, "firebaseLinked") ? " الحساب مرتبط الآن: سيُفصل حتى يكتب صاحبه الرمز الجديد." : ""), "");
            if (text == null) return;
            try
            {
                var result = await ApiAsync("/admin/api/users/link-code", HttpMethod.Post,
                    new Dictionary<string, object> { { "username", username }, { "code", text.Trim().ToUpperInvariant() } }, true);
                await LoadUsersAsync();
                _accountStatus.Text = "رمز الربط الجديد للحساب " + username + ": " + StringValue(result, "code");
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
                ApplyWindowsTheme(dialog);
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
