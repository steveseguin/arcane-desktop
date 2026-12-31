using System;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace ArcaneDesktop
{
    internal sealed class ServiceOptions
    {
        public int Port { get; set; } = 8123;
        public int Idle { get; set; } = 15;
        public string Voice { get; set; } = Speech.Auto;
        public bool ReadReplies { get; set; }
        public bool EnglishVoice { get; set; }
        public bool TinyAsr { get; set; }
        public string StreamingAsr { get; set; }
        public string CohereModel { get; set; }
        public string CohereLanguage { get; set; } = "en";
        public string Native { get; set; } = "";
        public bool LoopbackApps { get; set; } = true;
        public string Origins { get; set; } = "";
        public bool Tray { get; set; }
        public bool GlobalCompanion { get; set; }
        public bool GlobalAssist { get; set; }
        public bool GlobalNavigate { get; set; }
        public bool Mcp { get; set; }
        public bool McpWorkspace { get; set; }
        public bool McpControl { get; set; }
        public bool McpServer { get; set; }
        public bool McpAgents { get; set; }
        public bool LaunchServer { get; set; }
        public bool Updates { get; set; }
        internal string Address => "http://127.0.0.1:" + Port;
        internal static bool Local(Uri url) => url.Host == "localhost" || url.Host == "127.0.0.1" || url.Host == "[::1]";
        static Uri Root(string origin)
        {
            if (origin.Contains("*") || !Uri.TryCreate(origin,UriKind.Absolute,out Uri url) ||
                (url.Scheme != "http" && url.Scheme != "https") || url.UserInfo.Length > 0 ||
                url.AbsolutePath != "/" || url.Query.Length > 0 || url.Fragment.Length > 0 ||
                !string.Equals(origin.TrimEnd('/'),url.GetLeftPart(UriPartial.Authority),StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Use complete web origins with scheme and port, without paths or wildcards.");
            return url;
        }
        string[] Allowed => Origins.Split(new[]{',',' ','\n','\r','\t'},StringSplitOptions.RemoveEmptyEntries);
        internal void Validate()
        {
            if (CohereModel!=null && CohereModel!=Speech.Transcribe2 && CohereModel!=Speech.TranscribeNano)
                throw new ArgumentException("Choose an available Cohere model.");
            if (string.IsNullOrEmpty(CohereLanguage)) CohereLanguage="en";
            if (!Speech.Languages.ContainsKey(CohereLanguage)) throw new ArgumentException("Choose a supported spoken language.");
            if (Port < 1024 || Port > 65535) throw new ArgumentException("Choose a port between 1024 and 65535.");
            if (Idle < 0 || Idle > 1440) throw new ArgumentException("Idle time must be between 0 and 1440 minutes.");
            foreach (string host in Allowed) Root(host);
            if (!string.IsNullOrEmpty(Native)) {
                var url = Root(Native);
                if (!Local(url) || url.Port == Port)
                    throw new ArgumentException("Choose a different local port for native speech.");
                Native = url.GetLeftPart(UriPartial.Authority);
            }
            if (Voice == Speech.Native && string.IsNullOrEmpty(Native))
                throw new ArgumentException("Set the native speech server address first.");
        }

        internal bool Allow(string origin)
        {
            if (origin == null || origin == Address) return true;
            try {
                var url = Root(origin);
                return (LoopbackApps && Local(url)) || Allowed.Any(s =>
                    string.Equals(s.TrimEnd('/'),origin,StringComparison.OrdinalIgnoreCase));
            } catch (ArgumentException) { return false; }
        }

        internal static ServiceOptions Read(string path)
        {
            if (!File.Exists(path)) return new ServiceOptions();
            var opt = new JavaScriptSerializer().Deserialize<ServiceOptions>(File.ReadAllText(path));
            opt.Validate();
            return opt;
        }

        internal void Save(string path)
        {
            Validate();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid() + ".tmp";
            try {
                File.WriteAllText(temp,Json.Write(this));
                if (File.Exists(path)) File.Replace(temp,path,null);
                else File.Move(temp,path);
            } finally { File.Delete(temp); }
        }
    }

    internal sealed class ServiceError : Exception
    {
        internal readonly int Status;
        internal readonly string Code;
        internal readonly int? RetryAfterSeconds;
        internal readonly bool IsTransient;
        internal bool IsModelSwap => ServerAdvice.IsModelSwapCode(Code);

        internal ServiceError(
            int status,
            string message,
            string code = "invalid_request_error",
            int? retryAfterSeconds = null,
            bool isTransient = false) : base(message)
        {
            Status = status;
            Code = code;
            RetryAfterSeconds = retryAfterSeconds;
            IsTransient = isTransient;
        }
    }
}
