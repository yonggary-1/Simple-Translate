// Simple Translate: loader window and the popup that translates copied text.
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
[assembly: AssemblyVersion("0.2.0.0")]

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
        public static readonly string[] Names = { "자동 (한국어 ↔ 외국어)", "중국어 간체", "일본어", "중국어 번체", "영어", "한국어" };
        static readonly string[] Targets = { null, "Simplified Chinese", "Japanese", "Traditional Chinese", "English", "Korean" };

        // Automatic: Korean goes to Simplified Chinese, everything else to Korean.
        public static string Target(int index, string text)
        {
            return Targets[index] ?? (MostlyKorean(text) ? "Simplified Chinese" : "Korean");
        }

        // The icon build.cmd puts into the exe.
        public static readonly Icon AppIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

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
        [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr window);

        enum State { Idle, Downloading, Loading, Loaded }

        readonly Label status = new Label { AutoSize = true, Margin = new Padding(3, 8, 3, 8) };
        readonly ComboBox model = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
        readonly Button download = new Button { Text = "모델 내려받기", AutoSize = true };
        readonly CheckBox explainer = new CheckBox { Text = "상세 풀이 모델도 받기 (3.35GB)", AutoSize = true };
        readonly RadioButton cpu = new RadioButton { Text = "CPU", AutoSize = true, Checked = true };
        readonly RadioButton gpu = new RadioButton { Text = "GPU", AutoSize = true };
        readonly Button load = new Button { Text = "모델 로드", AutoSize = true };
        readonly Button unload = new Button { Text = "언로드", AutoSize = true };
        readonly CheckBox watch = new CheckBox { Text = "복사하면 팝업으로 자동 번역", AutoSize = true, Checked = true };
        readonly TextBox input = Ui.Box(false);
        readonly ComboBox target = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
        readonly Button translate = new Button { Text = "번역", AutoSize = true };
        readonly Label hint = new Label { AutoSize = true, ForeColor = Color.DarkOrange };
        readonly TextBox output = Ui.Box(true);
        readonly PopupForm popup = new PopupForm();
        readonly System.Windows.Forms.Timer watchdog = new System.Windows.Forms.Timer { Interval = 1000 };
        readonly System.Windows.Forms.Timer copied = new System.Windows.Forms.Timer { Interval = 150 };
        State state;

        public MainForm()
        {
            Text = "Simple Translate";
            Font = new Font("Malgun Gothic", 9.5f);
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(560, 540);
            Icon = Ui.AppIcon;

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(10) };
            layout.Controls.Add(status);
            layout.Controls.Add(Row(new Label { Text = "번역 모델", AutoSize = true, Margin = new Padding(3, 6, 3, 0) }, model));
            layout.Controls.Add(Row(download, explainer));
            layout.Controls.Add(Row(cpu, gpu, load, unload));
            layout.Controls.Add(watch);
            layout.Controls.Add(input);
            layout.Controls.Add(Row(target, translate));
            layout.Controls.Add(hint);
            layout.Controls.Add(output);
            foreach (Control row in layout.Controls)
                layout.RowStyles.Add(row is TextBox ? new RowStyle(SizeType.Percent, 50) : new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);

            model.Items.AddRange(new object[] { "Hy-MT3 1.8B (번체 권장)", "Gemma 4 E2B (번역 + 상세 풀이)" });
            model.SelectedIndex = 0;
            target.Items.AddRange(Ui.Names);
            target.SelectedIndex = 0;

            download.Click += async (s, e) => await Download();
            load.Click += async (s, e) => await LoadModel();
            unload.Click += (s, e) => { Engine.Unload(); Set(State.Idle); };
            model.SelectedIndexChanged += async (s, e) => await SelectionChanged();
            gpu.CheckedChanged += async (s, e) => await SelectionChanged();
            explainer.CheckedChanged += (s, e) => Set(state);
            target.SelectedIndexChanged += (s, e) => ShowHint();
            translate.Click += async (s, e) => await Translate();
            watch.CheckedChanged += (s, e) =>
            {
                if (!watch.Checked) popup.Hide();
                else if (state == State.Loaded) popup.TranslateClipboard();
            };
            popup.Dismissed += () => watch.Checked = false;

            copied.Tick += (s, e) => // programs often write the clipboard several times per copy
            {
                copied.Stop();
                if (watch.Checked && state == State.Loaded) popup.TranslateClipboard();
            };
            watchdog.Tick += (s, e) =>
            {
                if (state != State.Loaded || Engine.Translator.Loaded) return;
                Engine.Unload();
                Set(State.Idle, "모델 서버가 종료되었습니다. 다시 로드해 주세요.");
            };
            watchdog.Start();
            FormClosed += (s, e) => Engine.Unload();
            Set(State.Idle);
        }

        bool Gemma { get { return model.SelectedIndex == 1; } }

        static FlowLayoutPanel Row(params Control[] controls)
        {
            var row = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
            row.Controls.AddRange(controls);
            return row;
        }

        // The only place that enables or disables controls: everything follows from the state.
        void Set(State next, string message = null)
        {
            state = next;
            var idle = state == State.Idle;
            var ready = Files.Ready(Gemma);
            var hasExplainer = File.Exists(Files.Explainer.Path);
            model.Enabled = cpu.Enabled = gpu.Enabled = idle || state == State.Loaded;
            download.Enabled = idle && (!ready || (explainer.Checked && !hasExplainer));
            explainer.Enabled = idle && !Gemma && !hasExplainer;
            load.Enabled = idle && ready;
            unload.Enabled = state == State.Loading || state == State.Loaded;
            translate.Enabled = state == State.Loaded;
            status.Text = message ??
                (state == State.Loading ? "모델을 불러오는 중…"
                : state == State.Loaded ? "로드됨 (" + (gpu.Checked ? "GPU" : "CPU") + ")" + (Engine.CanExplain ? " · 상세 풀이 사용 가능" : "")
                : ready ? "모델이 준비되었습니다. 로드해 주세요."
                : "먼저 모델을 내려받아 주세요. (" + (Gemma ? "약 3.4GB" : "약 1.4GB") + ")");
            ShowHint();
        }

        void ShowHint()
        {
            hint.Text = Gemma && target.SelectedIndex == 3 ? "중국어 번체는 Hy-MT3를 권장합니다." : "";
        }

        async Task Download()
        {
            Set(State.Downloading, "내려받는 중…");
            string error = null;
            try { await Files.DownloadMissing(Gemma, explainer.Checked, text => status.Text = text); }
            catch (Exception ex) { error = "내려받지 못했습니다. " + ex.Message; }
            if (!IsDisposed) Set(State.Idle, error);
        }

        async Task LoadModel()
        {
            Set(State.Loading);
            try { await Engine.Load(Gemma, gpu.Checked); }
            catch (OperationCanceledException) { return; } // unloaded meanwhile; the unload already set the state
            catch (Exception ex)
            {
                Engine.Unload();
                Set(State.Idle, "로드하지 못했습니다. " + ex.Message);
                return;
            }
            Set(State.Loaded);
            if (watch.Checked) popup.TranslateClipboard();
        }

        // Choosing another model or device while one is loaded switches to it.
        async Task SelectionChanged()
        {
            if (state == State.Loaded)
            {
                Engine.Unload();
                if (Files.Ready(Gemma)) { await LoadModel(); return; }
                Set(State.Idle);
            }
            else Set(state);
        }

        async Task Translate()
        {
            var text = input.Text.Trim();
            if (text.Length == 0) { output.Text = "번역할 글을 위 칸에 입력해 주세요."; return; }
            translate.Enabled = false;
            output.Text = "번역 중…";
            try { output.Text = Ui.Lines(await Engine.Translate(text, Ui.Target(target.SelectedIndex, text), CancellationToken.None)); }
            catch (Exception ex) { output.Text = "번역하지 못했습니다. " + ex.Message; }
            translate.Enabled = state == State.Loaded;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            AddClipboardFormatListener(Handle);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x031D) { copied.Stop(); copied.Start(); } // WM_CLIPBOARDUPDATE
            base.WndProc(ref m);
        }
    }

    // Small always-on-top window: copied text, its meaning, then a word-by-word explanation.
    class PopupForm : Form
    {
        [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

        readonly TextBox source = Ui.Box(true);
        readonly TextBox meaning = Ui.Box(true);
        readonly TextBox detail = Ui.Box(true);
        CancellationTokenSource current = new CancellationTokenSource();

        public event Action Dismissed = delegate { }; // closed by the user

        public PopupForm()
        {
            Text = "Simple Translate";
            Font = new Font("Malgun Gothic", 10f);
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(440, 420);
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            StartPosition = FormStartPosition.Manual;
            var area = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(area.Right - Width - 16, area.Bottom - Height - 16);
            FormClosing += (s, e) =>
            {
                if (e.CloseReason != CloseReason.UserClosing) return;
                e.Cancel = true;
                Hide();
                Dismissed();
            };

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(6) };
            foreach (var percent in new[] { 20, 25, 55 }) layout.RowStyles.Add(new RowStyle(SizeType.Percent, percent));
            meaning.Font = new Font(Font, FontStyle.Bold);
            layout.Controls.Add(source);
            layout.Controls.Add(meaning);
            layout.Controls.Add(detail);
            Controls.Add(layout);
        }

        // Appear above other windows without taking the keyboard from the program in use.
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= 0x00000008; return p; } // WS_EX_TOPMOST
        }

        static bool CopiedHere()
        {
            uint process;
            GetWindowThreadProcessId(GetClipboardOwner(), out process);
            return process == System.Diagnostics.Process.GetCurrentProcess().Id;
        }

        public async void TranslateClipboard()
        {
            if (Visible && CopiedHere()) return; // copying a result out of this program
            string text;
            try
            {
                // Password managers mark what clipboard tools should leave alone.
                if (Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing")) return;
                text = Clipboard.GetText().Trim();
            }
            catch (ExternalException) { return; } // another program holds the clipboard

            if (!Visible) Show();
            if (text.Length == 0)
            {
                if (source.Text.Length == 0) meaning.Text = "문장을 복사하면 여기에 번역합니다.";
                return;
            }
            current.Cancel(); // only the latest copy matters
            var cancel = (current = new CancellationTokenSource()).Token;
            source.Text = Ui.Lines(text);
            detail.Text = "";
            if (text.Length > 2000) { meaning.Text = "팝업은 2,000자까지 번역합니다."; return; }

            meaning.Text = "번역 중…";
            var box = meaning;
            try
            {
                var target = Ui.Target(0, text);
                var result = await Engine.Translate(text, target, cancel);
                if (cancel.IsCancellationRequested) return;
                meaning.Text = Ui.Lines(result);
                box = detail;
                if (!Engine.CanExplain) { detail.Text = "상세 풀이는 '상세 풀이 모델'을 받은 뒤 다시 로드하면 나옵니다."; return; }
                detail.Text = "풀이 중…";
                // Explain the foreign side: the copied text, or its translation when Korean was copied.
                var explanation = await Engine.Explain(target == "Korean" ? text : result, cancel);
                if (!cancel.IsCancellationRequested) detail.Text = Ui.Lines(explanation);
            }
            catch (Exception ex)
            {
                if (!cancel.IsCancellationRequested) box.Text = "번역하지 못했습니다. " + ex.Message;
            }
        }
    }
}
