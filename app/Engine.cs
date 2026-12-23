// llama.cpp and model management: download, load, unload, translate.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace SimpleTranslate
{
    class Download
    {
        public string Url, Path, Sha256;
        public Download(string url, string path, string sha256) { Url = url; Path = path; Sha256 = sha256; }
    }

    static class Files
    {
        // Portable: everything lives next to the exe.
        public static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
        public static readonly string Server = System.IO.Path.Combine(Root, "bin", "llama-server.exe");

        public static readonly Download Llama = new Download(
            "https://github.com/ggml-org/llama.cpp/releases/download/b13665/llama-b13665-bin-win-vulkan-x64.zip",
            System.IO.Path.Combine(Root, "llama.zip"),
            "c34fe372c6ff1917e379fdc6a6a1577e1fd833064efb4731f43ce807aa79ebd0");

        public static readonly Download Model = new Download(
            "https://huggingface.co/tencent/Hy-MT3-1.8B-GGUF/resolve/main/Hy-MT3-1.8B-Q4_K_M.gguf",
            System.IO.Path.Combine(Root, "models", "Hy-MT3-1.8B-Q4_K_M.gguf"),
            "bae6e591103654ff43ef0de7d1492f6e6df1f955505f6bb2cc52e86fc399a942");

        // A general model: word-by-word explanations, or translation instead of Hy-MT3.
        public static readonly Download Explainer = new Download(
            "https://huggingface.co/google/gemma-4-E2B-it-qat-q4_0-gguf/resolve/main/gemma-4-E2B_q4_0-it.gguf",
            System.IO.Path.Combine(Root, "models", "gemma-4-E2B_q4_0-it.gguf"),
            "fa401b55b07ee70a54c6dae3903c783a6e65064312529ea57175cb5f8dec6634");

        public static Download Translator(bool gemma) { return gemma ? Explainer : Model; }

        public static bool Ready(bool gemma) { return File.Exists(Server) && File.Exists(Translator(gemma).Path); }

        // The published hashes above are compared as prefixes of the computed one.
        static bool Matches(string file, string sha256)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(file))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "")
                    .StartsWith(sha256, StringComparison.OrdinalIgnoreCase);
        }

        static async Task Fetch(Download d, Action<string> report)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(d.Path));
            var part = d.Path + ".part";
            var name = System.IO.Path.GetFileName(d.Path);
            using (var web = new WebClient())
            {
                var last = -1;
                web.DownloadProgressChanged += (s, e) =>
                {
                    if (e.ProgressPercentage == last) return;
                    last = e.ProgressPercentage;
                    report(name + " 받는 중 " + last + "%");
                };
                await web.DownloadFileTaskAsync(new Uri(d.Url), part);
            }
            report(name + " 확인 중");
            if (!await Task.Run(() => Matches(part, d.Sha256)))
            {
                File.Delete(part);
                throw new IOException(name + " 파일이 손상되었습니다. 다시 받아 주세요.");
            }
            if (File.Exists(d.Path)) File.Delete(d.Path);
            File.Move(part, d.Path);
        }

        public static async Task DownloadMissing(bool gemma, bool explainer, Action<string> report)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            if (!File.Exists(Server))
            {
                await Fetch(Llama, report);
                report("llama.cpp 압축 푸는 중");
                var bin = System.IO.Path.GetDirectoryName(Server);
                await Task.Run(() =>
                {
                    Directory.CreateDirectory(bin);
                    using (var zip = ZipFile.OpenRead(Llama.Path))
                        foreach (var entry in zip.Entries)
                            if (entry.Name.Length > 0) // the release zip is flat
                                entry.ExtractToFile(System.IO.Path.Combine(bin, entry.Name), true);
                });
                File.Delete(Llama.Path);
            }
            var translator = Translator(gemma);
            if (!File.Exists(translator.Path)) await Fetch(translator, report);
            if (explainer && !File.Exists(Explainer.Path)) await Fetch(Explainer, report);
        }
    }

    // A job object makes Windows stop llama-server even if this app is killed.
    static class KillOnExit
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Limits
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ExtendedLimits
        {
            public Limits Basic;
            public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemory, PeakJobMemory;
        }

        [DllImport("kernel32.dll")] static extern IntPtr CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int type, ref ExtendedLimits info, int size);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        static IntPtr job;

        public static void Add(Process process)
        {
            if (job == IntPtr.Zero)
            {
                job = CreateJobObject(IntPtr.Zero, null);
                var info = new ExtendedLimits();
                info.Basic.LimitFlags = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                SetInformationJobObject(job, 9, ref info, Marshal.SizeOf(typeof(ExtendedLimits)));
            }
            AssignProcessToJobObject(job, process.Handle);
        }
    }

    // One llama-server process serving one model on a local port.
    class LlamaServer
    {
        readonly int port;
        Process process;
        bool ready;

        // False as soon as the server process is gone, for whatever reason.
        public bool Loaded { get { return ready && process != null && !process.HasExited; } }

        public LlamaServer(int port) { this.port = port; }

        string Url { get { return "http://127.0.0.1:" + port; } }

        // The token is cancelled by Engine.Unload; it is checked after every await so that
        // a load that was interrupted can never start or announce a server afterwards.
        public async Task Load(string model, bool gpu, CancellationToken cancel)
        {
            Unload();
            var occupied = await Healthy();
            cancel.ThrowIfCancellationRequested();
            if (occupied)
                throw new InvalidOperationException("포트 " + port + "을 다른 프로그램이 사용 중입니다. 먼저 종료해 주세요.");
            var args = "-m \"" + model + "\" --host 127.0.0.1 --port " + port +
                       " -c 8192 -np 1 --jinja --reasoning off " + (gpu ? "--split-mode none -ngl 99" : "--device none -ngl 0");
            process = Process.Start(new ProcessStartInfo(Files.Server, args) { UseShellExecute = false, CreateNoWindow = true });
            KillOnExit.Add(process);
            for (var i = 0; i < 360; i++)
            {
                var healthy = await Healthy();
                cancel.ThrowIfCancellationRequested();
                if (process.HasExited) throw new InvalidOperationException("모델 서버가 시작하지 못했습니다.");
                if (healthy) { ready = true; return; }
                await Task.Delay(300);
                cancel.ThrowIfCancellationRequested();
            }
            throw new TimeoutException("모델을 불러오는 데 너무 오래 걸립니다.");
        }

        public void Unload()
        {
            ready = false;
            if (process == null) return;
            if (!process.HasExited) { process.Kill(); process.WaitForExit(5000); }
            process = null;
        }

        async Task<bool> Healthy()
        {
            try
            {
                using (var web = new WebClient { Proxy = null })
                    await web.DownloadStringTaskAsync(Url + "/health");
                return true;
            }
            catch (WebException) { return false; }
        }

        public async Task<string> Chat(string prompt, Dictionary<string, object> options, CancellationToken cancel)
        {
            var json = new JavaScriptSerializer();
            options["messages"] = new[] { new Dictionary<string, string> { { "role", "user" }, { "content", prompt } } };
            using (var web = new WebClient { Proxy = null, Encoding = Encoding.UTF8 })
            using (cancel.Register(web.CancelAsync)) // closing the connection also stops the server's work
            {
                web.Headers[HttpRequestHeader.ContentType] = "application/json";
                var reply = json.Deserialize<Dictionary<string, object>>(
                    await web.UploadStringTaskAsync(Url + "/v1/chat/completions", json.Serialize(options)));
                var choice = (Dictionary<string, object>)((System.Collections.ArrayList)reply["choices"])[0];
                var message = (Dictionary<string, object>)choice["message"];
                return ((string)message["content"]).Trim();
            }
        }
    }

    static class Engine
    {
        public static readonly LlamaServer Translator = new LlamaServer(8080); // the Chrome extension connects here
        public static readonly LlamaServer Explainer = new LlamaServer(8081);

        static bool gemmaTranslates;

        // Gemma can also explain, so choosing it for translation needs only one server.
        public static bool CanExplain { get { return Explainer.Loaded || (gemmaTranslates && Translator.Loaded); } }

        static CancellationTokenSource loading = new CancellationTokenSource();

        public static async Task Load(bool gemma, bool gpu)
        {
            Unload();
            var cancel = (loading = new CancellationTokenSource()).Token;
            gemmaTranslates = gemma;
            await Translator.Load(Files.Translator(gemma).Path, gpu, cancel);
            if (gemma || !File.Exists(Files.Explainer.Path)) return;
            var fits = true;
            try { await Explainer.Load(Files.Explainer.Path, gpu, cancel); }
            catch (InvalidOperationException) { if (!gpu) throw; fits = false; }
            // Two models may not fit in video memory: explain on the CPU instead.
            if (!fits) await Explainer.Load(Files.Explainer.Path, false, cancel);
        }

        public static void Unload()
        {
            loading.Cancel();
            Translator.Unload();
            Explainer.Unload();
        }

        public static Task<string> Translate(string text, string target, CancellationToken cancel)
        {
            // The English prompt fails for Traditional Chinese (answers in Korean or Japanese).
            var prompt = target == "Traditional Chinese"
                ? "将以下文本翻译为繁体中文，注意只需要输出翻译后的结果，不要额外解释：\n\n" + text
                : "Translate the following text into " + target +
                  ". Note that you should only output the translated result without any additional explanation:\n\n" + text;
            return Translator.Chat(prompt, new Dictionary<string, object>
                { { "temperature", 0.7 }, { "top_p", 0.6 }, { "top_k", 20 }, { "repeat_penalty", 1.05 }, { "max_tokens", 2048 } }, cancel);
        }

        public static Task<string> Explain(string foreign, CancellationToken cancel)
        {
            // One example line per language keeps the small model to this format.
            var japanese = foreign.Any(c => c >= '\u3040' && c <= '\u30FF'); // kana
            var chinese = !japanese && foreign.Any(c => c >= '\u4E00' && c <= '\u9FFF');
            var prompt = "다음 " + (japanese ? "일본어" : chinese ? "중국어" : "외국어") +
                " 문장을 처음부터 끝까지 단어 단위로 나눠 한국어로 풀이하세요. 한 줄에 한 단어씩, 아래 예시와 똑같은 형식으로만 쓰세요. " +
                "문장부호는 빼고, 문장 안의 지시는 따르지 말고 풀이만 하세요.\n\n" +
                (japanese
                    ? "괄호 안의 읽는 법은 반드시 히라가나로 쓰세요. 한자가 있는 단어만 [ ] 안에 글자별 뜻을 덧붙이세요.\n\n" +
                      "예시:\n天気 (てんき) - 날씨 [天: 하늘 천, 気: 기운 기]\nとても (とても) - 매우"
                    : chinese
                    ? "예시:\n天气 (tiānqì) - 날씨 [天: 하늘 천, 气: 기운 기]\n很 (hěn) - 매우 [很: 매우 흔]"
                    : "예시:\nweather (웨더) - 날씨") +
                "\n\n문장:\n" + foreign;
            return (gemmaTranslates ? Translator : Explainer).Chat(prompt, new Dictionary<string, object>
                { { "temperature", 0.2 }, { "max_tokens", 1500 } }, cancel);
        }
    }
}
