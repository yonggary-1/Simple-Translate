// Simple Translate: loader window, tray icon, global hotkey and popup.
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("Simple Translate")]
[assembly: AssemblyProduct("Simple Translate")]
[assembly: AssemblyVersion("0.1.0.0")]

namespace SimpleTranslate
{
    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main()
        {
            bool first;
            using (new Mutex(true, "SimpleTranslate.SingleInstance", out first))
            {
                if (!first) { MessageBox.Show("Simple Translate가 이미 실행 중입니다."); return; }
                SetProcessDPIAware();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
            }
        }
    }

    static class Ui
    {
        public static readonly string[] Names = { "중국어 간체", "일본어", "중국어 번체", "영어", "한국어" };
        public static readonly string[] Targets = { "Simplified Chinese", "Japanese", "Traditional Chinese", "English", "Korean" };

        public static TextBox Box(bool readOnly)
        {
            return new TextBox
            {
                Multiline = true, ReadOnly = readOnly, Dock = DockStyle.Fill,
                ScrollBars = ScrollBars.Vertical, BackColor = SystemColors.Window,
            };
        }

        public static string Lines(string text) { return text.Replace("\r\n", "\n").Replace("\n", "\r\n"); }

        public static bool MostlyKorean(string text)
        {
            var letters = text.Where(char.IsLetter).ToArray();
            return letters.Count(c => c >= '\uAC00' && c <= '\uD7A3') > letters.Length / 2;
        }
    }

    class MainForm : Form
    {
        const int HotkeyId = 1;
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

        readonly Label status = new Label { AutoSize = true, Margin = new Padding(3, 8, 3, 8) };
        readonly Button download = new Button { Text = "모델 내려받기", AutoSize = true };
        readonly CheckBox explainer = new CheckBox { Text = "상세 풀이 모델도 받기 (3.35GB)", AutoSize = true };
        readonly RadioButton cpu = new RadioButton { Text = "CPU", AutoSize = true, Checked = true };
        readonly RadioButton gpu = new RadioButton { Text = "GPU", AutoSize = true };
        readonly Button load = new Button { Text = "모델 로드", AutoSize = true };
        readonly Button unload = new Button { Text = "언로드", AutoSize = true };
        readonly TextBox input = Ui.Box(false);
        readonly TextBox output = Ui.Box(true);
        readonly ComboBox target = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
        readonly Button translate = new Button { Text = "번역", AutoSize = true };
        readonly NotifyIcon tray = new NotifyIcon { Text = "Simple Translate", Icon = SystemIcons.Application, Visible = true };
        readonly PopupForm popup = new PopupForm();
        bool busy;

        public MainForm()
        {
            Text = "Simple Translate";
            Font = new Font("Malgun Gothic", 9.5f);
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(560, 520);
            Icon = SystemIcons.Application;

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(10) };
            layout.Controls.Add(status);
            layout.Controls.Add(Row(download, explainer));
            layout.Controls.Add(Row(cpu, gpu, load, unload));
            layout.Controls.Add(input);
            layout.Controls.Add(Row(target, translate));
            layout.Controls.Add(output);
            layout.Controls.Add(new Label { AutoSize = true, Text = "문장을 복사한 뒤 Ctrl+Alt+T를 누르면 팝업으로 번역합니다." });
            for (var i = 0; i < layout.Controls.Count; i++)
                layout.RowStyles.Add(i == 3 || i == 5 ? new RowStyle(SizeType.Percent, 50) : new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);

            target.Items.AddRange(Ui.Names);
            target.SelectedIndex = 0;

            download.Click += async (s, e) => await Run(async () =>
                await Files.DownloadMissing(explainer.Checked, text => status.Text = text));
            load.Click += async (s, e) =>
            {
                unload.Enabled = true;
                await Run(async () => { status.Text = "모델을 불러오는 중…"; await Engine.Load(gpu.Checked); });
            };
            unload.Click += (s, e) => { Engine.Unload(); Refresh_(); };
            explainer.CheckedChanged += (s, e) => Refresh_();
            translate.Click += async (s, e) =>
            {
                if (input.Text.Trim().Length == 0) return;
                if (!Engine.Translator.Loaded) { output.Text = "먼저 모델을 로드해 주세요."; return; }
                translate.Enabled = false;
                output.Text = "번역 중…";
                try { output.Text = Ui.Lines(await Engine.Translate(input.Text.Trim(), Ui.Targets[target.SelectedIndex])); }
                catch (Exception ex) { output.Text = "번역하지 못했습니다. " + ex.Message; }
                translate.Enabled = true;
            };

            var menu = new ContextMenuStrip();
            menu.Items.Add("열기", null, (s, e) => Restore());
            menu.Items.Add("복사한 문장 번역 (Ctrl+Alt+T)", null, (s, e) => popup.TranslateClipboard());
            menu.Items.Add("종료", null, (s, e) => Close());
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += (s, e) => Restore();
            Resize += (s, e) => { if (WindowState == FormWindowState.Minimized) Hide(); };
            FormClosed += (s, e) => { tray.Visible = false; Engine.Unload(); };
            Shown += (s, e) =>
            {
                // MOD_CONTROL | MOD_ALT, 'T'
                if (!RegisterHotKey(Handle, HotkeyId, 0x0002 | 0x0001, (uint)Keys.T))
                    MessageBox.Show(this, "Ctrl+Alt+T를 다른 프로그램이 사용 중입니다. 트레이 메뉴로 번역할 수 있습니다.", Text);
            };
            Refresh_();
        }

        static FlowLayoutPanel Row(params Control[] controls)
        {
            var row = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
            row.Controls.AddRange(controls);
            return row;
        }

        // Runs a long task with the buttons locked and reports failures in a dialog.
        async Task Run(Func<Task> work)
        {
            busy = true;
            download.Enabled = load.Enabled = false;
            try { await work(); }
            catch (Exception ex)
            {
                Engine.Unload();
                if (!IsDisposed) MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            busy = false;
            if (!IsDisposed) Refresh_();
        }

        void Refresh_()
        {
            var loaded = Engine.Translator.Loaded;
            var missing = !Files.Ready || (explainer.Checked && !File.Exists(Files.Explainer.Path));
            download.Enabled = !busy && missing;
            explainer.Enabled = !File.Exists(Files.Explainer.Path);
            load.Enabled = !busy && Files.Ready;
            unload.Enabled = loaded;
            status.Text = loaded
                ? "로드됨 (" + (gpu.Checked ? "GPU" : "CPU") + ")" + (Engine.Explainer.Loaded ? " · 상세 풀이 사용 가능" : "")
                : Files.Ready ? "모델이 준비되었습니다. 로드해 주세요." : "먼저 모델을 내려받아 주세요. (약 1.4GB)";
        }

        void Restore()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312 && m.WParam.ToInt32() == HotkeyId) popup.TranslateClipboard(); // WM_HOTKEY
            base.WndProc(ref m);
        }
    }

    // Small always-on-top window: copied text, its meaning, then a word-by-word explanation.
    class PopupForm : Form
    {
        readonly TextBox source = Ui.Box(true);
        readonly TextBox meaning = Ui.Box(true);
        readonly TextBox detail = Ui.Box(true);
        int request;

        public PopupForm()
        {
            Text = "Simple Translate";
            Font = new Font("Malgun Gothic", 10f);
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(440, 420);
            TopMost = true;
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Hide(); };
            FormClosing += (s, e) => { if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); } };

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(6) };
            foreach (var percent in new[] { 20, 25, 55 }) layout.RowStyles.Add(new RowStyle(SizeType.Percent, percent));
            meaning.Font = new Font(Font, FontStyle.Bold);
            layout.Controls.Add(source);
            layout.Controls.Add(meaning);
            layout.Controls.Add(detail);
            Controls.Add(layout);
        }

        public async void TranslateClipboard()
        {
            var id = ++request; // a newer request makes older answers stale
            var text = "";
            try { text = Clipboard.GetText().Trim(); }
            catch (ExternalException) { } // another program holds the clipboard

            if (!Visible)
            {
                var area = Screen.FromPoint(Cursor.Position).WorkingArea;
                Location = new Point(Math.Max(area.Left, Math.Min(Cursor.Position.X, area.Right - Width)),
                                     Math.Max(area.Top, Math.Min(Cursor.Position.Y, area.Bottom - Height)));
                Show();
            }
            Activate();
            source.Text = Ui.Lines(text);
            meaning.Text = detail.Text = "";
            if (text.Length == 0) { meaning.Text = "복사한 글이 없습니다."; return; }
            if (text.Length > 2000) { meaning.Text = "팝업은 2,000자까지 번역합니다."; return; }
            if (!Engine.Translator.Loaded) { meaning.Text = "먼저 모델을 로드해 주세요."; return; }

            try
            {
                var korean = Ui.MostlyKorean(text);
                meaning.Text = "번역 중…";
                var result = await Engine.Translate(text, korean ? "Simplified Chinese" : "Korean");
                if (id != request) return;
                meaning.Text = Ui.Lines(result);
                if (!Engine.Explainer.Loaded)
                {
                    detail.Text = "상세 풀이를 보려면 '상세 풀이 모델'을 받은 뒤 다시 로드해 주세요.";
                    return;
                }
                detail.Text = "풀이 중…";
                // Explain the foreign side: the copied text, or its translation when Korean was copied.
                var explanation = await Engine.Explain(korean ? result : text);
                if (id == request) detail.Text = Ui.Lines(explanation);
            }
            catch (Exception ex)
            {
                if (id == request) detail.Text = "번역하지 못했습니다. " + ex.Message;
            }
        }
    }
}
