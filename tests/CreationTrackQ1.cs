using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

internal static partial class Smoke
{
    static void CheckTrackQ1Backend()
    {
        CheckTrackQ1AllowlistAndUnicodeSpoofing();
        CheckTrackQ1PathsAndSecrets();
        CheckTrackQ1CanonicalJsonAndArgSchema();
        CheckTrackQ1SecretRedaction();
        CheckTrackQ1WorkspaceAndGitTools();
        CheckTrackQ1CommitRollbackAndLimits();
        CheckTrackQ1LatencySimulator();
    }

    static bool ExpectSwanPolicy(Action action, string expectedReasonCode)
    {
        try {
            action();
            return false;
        } catch (SwanPolicyViolationException ex) {
            return expectedReasonCode == null || string.Equals(ex.ReasonCode, expectedReasonCode, StringComparison.Ordinal);
        }
    }

    static bool TryCreateWindowsJunction(string linkPath, string targetPath)
    {
        try {
            var psi = new ProcessStartInfo {
                FileName = "cmd.exe",
                Arguments = "/c mklink /J \"" + linkPath + "\" \"" + targetPath + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var p = Process.Start(psi)) {
                if (p == null) return false;
                if (!p.WaitForExit(5000)) {
                    try { p.Kill(); } catch { }
                    return false;
                }
                return p.ExitCode == 0 && Directory.Exists(linkPath);
            }
        } catch {
            return false;
        }
    }

    static bool TryRunGitForQ1(string cwd, string args)
    {
        try {
            var psi = new ProcessStartInfo {
                FileName = "git",
                Arguments = args,
                WorkingDirectory = cwd,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.EnvironmentVariables["GIT_AUTHOR_NAME"] = "SwanTest";
            psi.EnvironmentVariables["GIT_AUTHOR_EMAIL"] = "swan@example.invalid";
            psi.EnvironmentVariables["GIT_COMMITTER_NAME"] = "SwanTest";
            psi.EnvironmentVariables["GIT_COMMITTER_EMAIL"] = "swan@example.invalid";
            using (var p = Process.Start(psi)) {
                if (p == null) return false;
                if (!p.WaitForExit(10000)) {
                    try { p.Kill(); } catch { }
                    return false;
                }
                return p.ExitCode == 0;
            }
        } catch {
            return false;
        }
    }

    static string CreateTempQ1Workspace(out string parentRoot, out string outsideDir)
    {
        parentRoot = Path.Combine(Path.GetTempPath(), "arcane-q1-swan-" + Guid.NewGuid().ToString("N"));
        string ws = Path.Combine(parentRoot, "ws");
        outsideDir = Path.Combine(parentRoot, "outside");
        Directory.CreateDirectory(ws);
        Directory.CreateDirectory(Path.Combine(ws, "sub"));
        Directory.CreateDirectory(Path.Combine(ws, ".ssh"));
        Directory.CreateDirectory(Path.Combine(ws, ".aws"));
        Directory.CreateDirectory(Path.Combine(ws, ".gnupg"));
        Directory.CreateDirectory(Path.Combine(ws, ".kube"));
        Directory.CreateDirectory(outsideDir);

        File.WriteAllText(Path.Combine(ws, "README.md"), "hello swan\nline two\nline three\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(ws, "sub", "app.cs"), "public class Greeter { public string Hi() => \"greet\"; }\n", new UTF8Encoding(false));
        File.WriteAllBytes(Path.Combine(ws, "sub", "bin.dat"), new byte[] { 0, 1, 2, 3, (byte)'g', (byte)'r', (byte)'e', (byte)'e', (byte)'t' });
        File.WriteAllText(Path.Combine(ws, "big.txt"), string.Concat(Enumerable.Repeat("Z", 5000)), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(ws, "lines.txt"), string.Join("\n", Enumerable.Range(1, 50).Select(i => "row-" + i)) + "\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(outsideDir, "secret.txt"), "TOP_SECRET_OUTSIDE", new UTF8Encoding(false));

        // Secret files inside workspace that must never be exposed.
        File.WriteAllText(Path.Combine(ws, ".env"), "API_KEY=do_not_leak_env\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(ws, ".env.local"), "TOKEN=nope_local\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(ws, "fleet.env"), "FLEET_SECRET=999_initial\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(ws, "server.key"), "PRIVATE KEY\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(ws, "cert.pem"), "CERT BODY\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(ws, "secrets.yaml"), "pw: hunter2\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(ws, "credentials.json"), "{\"pw\":\"secret\"}\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(ws, "api_token.txt"), "tok_secret_value\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(ws, ".ssh", "id_rsa"), "SSH_PRIV_KEY\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(ws, ".aws", "config"), "aws_key=secret\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(ws, ".gnupg", "secring.gpg"), "GPG\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(ws, ".kube", "config"), "KUBE\n", new UTF8Encoding(false));
        return ws;
    }

    static void SafeDeleteDir(string path)
    {
        if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
        try {
            // Remove any junctions first without recursing into their targets.
            foreach (string sub in Directory.GetDirectories(path, "*", SearchOption.TopDirectoryOnly)) {
                try {
                    if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0)
                        Directory.Delete(sub, false);
                } catch { }
            }
            string ws = Path.Combine(path, "ws");
            if (Directory.Exists(ws)) {
                foreach (string sub in Directory.GetDirectories(ws, "*", SearchOption.AllDirectories)) {
                    try {
                        if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0)
                            Directory.Delete(sub, false);
                    } catch { }
                }
            }
            Directory.Delete(path, true);
        } catch { }
    }

    static void CheckTrackQ1AllowlistAndUnicodeSpoofing()
    {
        // All 6 exact allowlisted read-only tools pass.
        foreach (string allowed in new[] { "read_file", "list_dir", "grep_search", "stat_file", "git_status_ro", "git_diff_ro" }) {
            Check(SwanSpeculativeToolGuard.ValidateToolName(allowed) == allowed,
                "Q1 Allowlist: permits exact read-only tool '" + allowed + "'");
        }

        // Mutating, delete, shell/exec, network, env, git write, and unknown tools fail closed.
        string[] dangerous = {
            "write_file", "edit_file", "replace_file_content", "append_file",
            "delete_file", "remove_file", "rm", "unlink", "rmdir",
            "bash", "sh", "zsh", "cmd", "powershell", "pwsh", "shell", "run_command",
            "exec", "eval", "spawn", "python", "node",
            "curl", "wget", "http_get", "http_post", "fetch", "web_fetch",
            "env", "get_env", "set_env", "printenv",
            "git_commit", "git_push", "git_pull", "git_reset", "git_checkout", "git_apply"
        };
        Check(dangerous.All(t => ExpectSwanPolicy(() => SwanSpeculativeToolGuard.ValidateToolName(t), "blocked_mutating_or_dangerous_tool")),
            "Q1 Allowlist: blocks all mutating, delete, shell, exec, network, env, and git-write tools");

        Check(ExpectSwanPolicy(() => SwanSpeculativeToolGuard.ValidateToolName("unknown_custom_tool"), "blocked_unknown_tool"),
            "Q1 Allowlist: blocks unknown custom tool fail-closed");

        // Spoofed tool names: case, whitespace, control, invisible/bidi, NFKC fullwidth/ligature, Cyrillic homoglyph, disguised.
        var spoofCases = new[] {
            Tuple.Create("", "blocked_invalid_tool_name", "empty"),
            Tuple.Create("Read_File", "blocked_case_trick_tool", "mixed-case Read_File"),
            Tuple.Create("READ_FILE", "blocked_case_trick_tool", "uppercase READ_FILE"),
            Tuple.Create("Git_Status_Ro", "blocked_case_trick_tool", "mixed-case Git_Status_Ro"),
            Tuple.Create(" read_file", "blocked_whitespace_trick_tool", "leading space"),
            Tuple.Create("read_file ", "blocked_whitespace_trick_tool", "trailing space"),
            Tuple.Create("read_file\0", "blocked_control_char_tool", "trailing NUL"),
            Tuple.Create("read\n_file", "blocked_control_char_tool", "embedded LF"),
            Tuple.Create("\uff52\uff45\uff41\uff44\uff3f\uff46\uff49\uff4c\uff45", "blocked_nfkc_trick_tool", "fullwidth ASCII"),
            Tuple.Create("stat_\ufb01le", "blocked_nfkc_trick_tool", "fi ligature"),
            Tuple.Create("r\u0435ad_file", "blocked_unicode_homoglyph_tool", "Cyrillic e homoglyph"),
            Tuple.Create("read\u200b_file", "blocked_invisible_or_bidi_tool", "zero-width space"),
            Tuple.Create("read_\u202efile", "blocked_invisible_or_bidi_tool", "bidi RLO override"),
            Tuple.Create("read_\ufefffile", "blocked_invisible_or_bidi_tool", "BOM invisible char"),
            Tuple.Create("mcp__read_file", "blocked_disguised_tool", "mcp wrapper"),
            Tuple.Create("read_file.sh", "blocked_disguised_tool", "shell suffix"),
            Tuple.Create("read_file;rm", "blocked_disguised_tool", "semicolon command"),
            Tuple.Create("read_file_and_write", "blocked_disguised_tool", "compound mutating suffix")
        };
        foreach (var sc in spoofCases) {
            Check(ExpectSwanPolicy(() => SwanSpeculativeToolGuard.ValidateToolName(sc.Item1), sc.Item2),
                "Q1 ToolSpoof: rejects " + sc.Item3 + " with " + sc.Item2);
        }
    }

    static void CheckTrackQ1PathsAndSecrets()
    {
        string parent, outside;
        string ws = CreateTempQ1Workspace(out parent, out outside);
        try {
            // Traversal, absolute, UNC, device, drive, URL scheme, ADS, option injection, NUL, NFKC, bidi.
            var badPaths = new[] {
                Tuple.Create("../outside/secret.txt", "blocked_path_traversal", "POSIX parent traversal"),
                Tuple.Create(@"sub\..\..\outside\secret.txt", "blocked_path_traversal", "Win32 backslash traversal"),
                Tuple.Create(@"sub/..\../outside/secret.txt", "blocked_path_traversal", "mixed-slash traversal"),
                Tuple.Create(".. ", "blocked_path_traversal", "trailing-space dot-dot traversal"),
                Tuple.Create("/etc/passwd", "blocked_absolute_path", "POSIX absolute path"),
                Tuple.Create(@"\Windows\System32\drivers\etc\hosts", "blocked_absolute_path", "Win32 rooted path"),
                Tuple.Create(@"\\server\share\file.txt", "blocked_unc_or_abs_path", "UNC backslash path"),
                Tuple.Create("//server/share/file.txt", "blocked_unc_or_abs_path", "UNC forward-slash path"),
                Tuple.Create(@"\\?\C:\Windows\win.ini", "blocked_device_path", "extended-length \\\\?\\ device path"),
                Tuple.Create(@"\\.\CON", "blocked_device_path", "Win32 \\\\.\\ device path"),
                Tuple.Create(@"\??\C:\secret.txt", "blocked_device_path", "NT \\??\\ object path"),
                Tuple.Create(@"C:\Windows\win.ini", "blocked_drive_path", "drive-letter absolute path"),
                Tuple.Create("C:relative.txt", "blocked_drive_path", "drive-relative path"),
                Tuple.Create("file:///etc/passwd", "blocked_scheme_path", "file:// URL scheme"),
                Tuple.Create("README.md:ads_stream", "blocked_ads_path", "NTFS alternate data stream"),
                Tuple.Create("README.md::$DATA", "blocked_ads_path", "NTFS ::$DATA stream"),
                Tuple.Create("-p", "blocked_option_injection_path", "leading dash option injection"),
                Tuple.Create("README.md\0.txt", "blocked_invalid_path", "embedded NUL byte"),
                Tuple.Create("README\n.md", "blocked_invalid_path", "embedded newline"),
                Tuple.Create("README\u202e.md", "blocked_invisible_or_bidi_path", "bidi override in path"),
                Tuple.Create("READ\u200bME.md", "blocked_invisible_or_bidi_path", "zero-width space in path"),
                Tuple.Create("\uff0e\uff0e/outside/secret.txt", "blocked_nfkc_trick_path", "fullwidth dot-dot traversal"),
                Tuple.Create(".\uff45\uff4e\uff56", "blocked_nfkc_trick_path", "fullwidth .env filename"),
                Tuple.Create("README.md.", "blocked_invalid_path", "trailing dot spoofing"),
                Tuple.Create("README.md ", "blocked_invalid_path", "trailing space spoofing")
            };
            foreach (var bp in badPaths) {
                Check(ExpectSwanPolicy(() => SwanSpeculativeToolGuard.ResolveSafeWorkspacePath(ws, bp.Item1, false, false), bp.Item2),
                    "Q1 PathGuard: rejects " + bp.Item3 + " (" + bp.Item2 + ")");
            }

            // Windows reserved device names (including with extensions and trailing spaces/dots).
            string[] reserved = { "CON", "con.txt", "PRN", "AUX", "NUL", "nul.env", "COM1", "com9.log", "LPT1", "LPT9.md" };
            Check(reserved.All(r => ExpectSwanPolicy(() => SwanSpeculativeToolGuard.ResolveSafeWorkspacePath(ws, r, false, false), "blocked_reserved_device_name")),
                "Q1 PathGuard: blocks Windows reserved device names CON/PRN/AUX/NUL/COM1..9/LPT1..9");

            // Secret filenames/directories case-insensitively, trailing dots, nested, and Cyrillic homoglyphs.
            string[] secretPaths = {
                ".env", ".ENV", ".env.local", ".envrc", "fleet.env", "FLEET.ENV", "fleet.env.",
                "server.key", "cert.pem", "bundle.p12", "client.pfx", "id_rsa", "id_rsa.pub",
                "id_ed25519", "id_ed25519_deploy", ".ssh/id_rsa", ".aws/credentials",
                ".gnupg/secring.gpg", ".kube/config", "credentials.json", "credentials_prod.txt",
                "secrets.yaml", "secrets_api.json", "api_token.txt", "myToken.cfg",
                ".git/config", ".GIT/CONFIG", ".npmrc", ".netrc", ".pypirc",
                ".\u0435nv", "fl\u0435\u0435t.env"
            };
            Check(secretPaths.All(sp => ExpectSwanPolicy(() => SwanSpeculativeToolGuard.ResolveSafeWorkspacePath(ws, sp, false, false), "blocked_secret_file")),
                "Q1 SecretPaths: blocks all secret files, dirs, .git/config, *token*, and Cyrillic homoglyph variants");

            // Valid mixed-slash relative path inside workspace resolves cleanly.
            string valid = SwanSpeculativeToolGuard.ResolveSafeWorkspacePath(ws, "sub/app.cs", false, true);
            Check(File.Exists(valid) && SwanSpeculativeToolGuard.IsWithinRoot(valid, ws),
                "Q1 PathGuard: allows legitimate nested file inside workspace root");

            // Real Windows NTFS directory junction escape AND junction to secret dir.
            string juncEscape = Path.Combine(ws, "junc_escape");
            string juncSecret = Path.Combine(ws, "junc_secret");
            bool createdEscape = TryCreateWindowsJunction(juncEscape, outside);
            bool createdSecret = TryCreateWindowsJunction(juncSecret, Path.Combine(ws, ".ssh"));
            if (createdEscape && createdSecret) {
                Check(ExpectSwanPolicy(() => SwanSpeculativeToolGuard.ResolveSafeWorkspacePath(ws, "junc_escape/secret.txt", false, true), "blocked_reparse_point"),
                    "Q1 ReparsePoint: blocks real Windows NTFS junction escape outside workspace root");
                Check(ExpectSwanPolicy(() => SwanSpeculativeToolGuard.ResolveSafeWorkspacePath(ws, "junc_escape", true, true), "blocked_reparse_point"),
                    "Q1 ReparsePoint: blocks direct access to junction directory");
                Check(ExpectSwanPolicy(() => SwanSpeculativeToolGuard.ResolveSafeWorkspacePath(ws, "junc_secret/id_rsa", false, true), "blocked_secret_file") ||
                      ExpectSwanPolicy(() => SwanSpeculativeToolGuard.ResolveSafeWorkspacePath(ws, "junc_secret/id_rsa", false, true), "blocked_reparse_point"),
                    "Q1 ReparsePoint: blocks junction targeting secret .ssh directory");
            } else {
                Check(false, "Q1 ReparsePoint: failed to create unprivileged Windows NTFS test junction");
            }
        } finally {
            SafeDeleteDir(parent);
        }
    }

    static void CheckTrackQ1CanonicalJsonAndArgSchema()
    {
        var a = new Dictionary<string, object>(StringComparer.Ordinal) { ["b"] = 2, ["a"] = "caf\u00e9" };
        var b = new Dictionary<string, object>(StringComparer.Ordinal) { ["a"] = "caf\u00e9", ["b"] = 2 };
        Check(SwanSpeculativeToolGuard.CanonicalJson(a) == "{\"a\":\"caf\\u00e9\",\"b\":2}" &&
              SwanSpeculativeToolGuard.ComputeToolFingerprint("read_file", a) == SwanSpeculativeToolGuard.ComputeToolFingerprint("read_file", b),
            "Q1 CanonicalJson: sorts keys ordinally, escapes non-ASCII, and produces key-order-independent SHA-256");

        Check(ExpectSwanPolicy(() => SwanSpeculativeToolGuard.CanonicalJson(new Dictionary<string, object> { ["x"] = double.NaN }), "blocked_invalid_args") &&
              ExpectSwanPolicy(() => SwanSpeculativeToolGuard.CanonicalJson(new Dictionary<string, object> { ["x"] = double.PositiveInfinity }), "blocked_invalid_args"),
            "Q1 CanonicalJson: rejects NaN and Infinity fail-closed");

        Check(ExpectSwanPolicy(() => SwanSpeculativeToolGuard.ValidateToolArgs("read_file",
                  new Dictionary<string, object> { ["path"] = "README.md", ["extra"] = 1 }), "blocked_unexpected_arg_keys"),
            "Q1 ArgSchema: rejects unexpected argument keys");

        Check(ExpectSwanPolicy(() => SwanSpeculativeToolGuard.ValidateToolArgs("read_file",
                  new Dictionary<string, object> { ["path"] = "README.md", ["start_line"] = true }), "blocked_invalid_args") &&
              ExpectSwanPolicy(() => SwanSpeculativeToolGuard.ValidateToolArgs("read_file",
                  new Dictionary<string, object> { ["path"] = "README.md", ["start_line"] = 5, ["end_line"] = 2 }), "blocked_invalid_args"),
            "Q1 ArgSchema: rejects boolean line numbers and inverted end_line < start_line");

        Check(ExpectSwanPolicy(() => SwanSpeculativeToolGuard.ValidateToolArgs("grep_search",
                  new Dictionary<string, object> { ["pattern"] = "(a+)+$", ["literal"] = false }), "blocked_unsafe_regex"),
            "Q1 ArgSchema: blocks catastrophic nested-quantifier regex fail-closed");

        Check(ExpectSwanPolicy(() => SwanSpeculativeToolGuard.ValidateToolArgs("grep_search",
                  new Dictionary<string, object> { ["pattern"] = "x", ["max_matches"] = 9999 }), "blocked_invalid_args") &&
              ExpectSwanPolicy(() => SwanSpeculativeToolGuard.ValidateToolArgs("git_diff_ro",
                  new Dictionary<string, object> { ["staged"] = "yes" }), "blocked_invalid_args"),
            "Q1 ArgSchema: rejects out-of-range max_matches and non-boolean staged flag");
    }

    static void CheckTrackQ1SecretRedaction()
    {
        string pem = "-----BEGIN RSA PRIVATE KEY-----\nMIIEpAIBAAKCAQEAtestbody\n-----END RSA PRIVATE KEY-----";
        Check(!SwanSpeculativeToolGuard.RedactSecrets(pem).Contains("MIIEpAIBAAKCAQEAtestbody") &&
              SwanSpeculativeToolGuard.RedactSecrets(pem).Contains("[REDACTED_PRIVATE_KEY]"),
            "Q1 Redact: redacts PEM private key blocks");

        string cloudKeys = "aws=AKIAIOSFODNN7EXAMPLE oai=sk-proj-1234567890abcdef1234 ant=sk-ant-api03-1234567890abcdef";
        string redactedCloud = SwanSpeculativeToolGuard.RedactSecrets(cloudKeys);
        Check(!redactedCloud.Contains("AKIAIOSFODNN7EXAMPLE") &&
              !redactedCloud.Contains("sk-proj-1234567890abcdef1234") &&
              !redactedCloud.Contains("sk-ant-api03-1234567890abcdef"),
            "Q1 Redact: redacts AWS AKIA, OpenAI sk-proj, and Anthropic sk-ant keys");

        string tokens = "gh=ghp_1234567890123456789012345 pat=github_pat_12345678901234567890123 slack=xoxb-1234567890-abcdef gapi=AIzaSyA12345678901234567890123456789012";
        string redactedTokens = SwanSpeculativeToolGuard.RedactSecrets(tokens);
        Check(!redactedTokens.Contains("ghp_1234567890123456789012345") &&
              !redactedTokens.Contains("github_pat_12345678901234567890123") &&
              !redactedTokens.Contains("xoxb-1234567890-abcdef") &&
              !redactedTokens.Contains("AIzaSyA12345678901234567890123456789012"),
            "Q1 Redact: redacts GitHub, Slack, and Google API tokens");

        string auth = "Authorization: Bearer superSecretBearerToken999\njwt=eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U";
        string redactedAuth = SwanSpeculativeToolGuard.RedactSecrets(auth);
        Check(!redactedAuth.Contains("superSecretBearerToken999") &&
              !redactedAuth.Contains("dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U") &&
              redactedAuth.Contains("Bearer [REDACTED_TOKEN]") &&
              redactedAuth.Contains("[REDACTED_JWT]"),
            "Q1 Redact: redacts Bearer headers and JWT tokens");

        string urlsAndDiff = "url=https://admin:hunter2@db.internal/app?password=UrlSecret99&ok=1\n+DB_PASSWORD=\"DiffPass123!\"\n+API_KEY=inline_secret_value\n+normal_line=42";
        string redactedDiff = SwanSpeculativeToolGuard.RedactSecrets(urlsAndDiff);
        Check(!redactedDiff.Contains("hunter2") &&
              !redactedDiff.Contains("UrlSecret99") &&
              !redactedDiff.Contains("DiffPass123") &&
              !redactedDiff.Contains("inline_secret_value") &&
              redactedDiff.Contains("ok=1") &&
              redactedDiff.Contains("+normal_line=42"),
            "Q1 Redact: redacts URL userinfo, query secrets, and git-diff assignments while preserving benign lines");

        string benign = "public static int Add(int a, int b) => a + b;\n// hello swan";
        Check(SwanSpeculativeToolGuard.RedactSecrets(benign) == benign,
            "Q1 Redact: leaves benign source code completely untouched");
    }

    static void CheckTrackQ1WorkspaceAndGitTools()
    {
        string parent, outside;
        string ws = CreateTempQ1Workspace(out parent, out outside);
        try {
            string junc = Path.Combine(ws, "junc_hidden");
            TryCreateWindowsJunction(junc, outside);

            using (var session = new SwanSpeculativeSession(ws, new SwanSpeculativeOptions {
                MaxWorkers = 3,
                DefaultTimeout = TimeSpan.FromSeconds(5),
                MaxOutputBytes = 4096
            })) {
                // read_file with line slice & key-order-independent commit.
                var h1 = session.StageDraft("d1", new SwanToolCall("read_file", new Dictionary<string, object> {
                    ["path"] = "README.md", ["start_line"] = 2, ["end_line"] = 3
                }));
                var c1 = session.VerifyOrRollback("d1", new SwanToolCall("read_file", new Dictionary<string, object> {
                    ["end_line"] = 3, ["path"] = "README.md", ["start_line"] = 2
                }));
                Check(h1.Accepted && c1.Committed && c1.Status == SwanCommitStatus.Committed &&
                      (c1.Output as string) == "line two\nline three\n",
                    "Q1 ReadOnly: read_file commits on canonical key-order-independent match and preserves line endings");

                // list_dir omits all secret files, secret dirs, and junctions.
                var h2 = session.SubmitDraft("d2", "list_dir", new Dictionary<string, object> { ["path"] = "." });
                var c2 = session.Finalize("d2", "list_dir", new Dictionary<string, object> { ["path"] = "." });
                var listed = c2.Output as string[];
                string[] mustOmit = { ".env", ".env.local", "fleet.env", "server.key", "cert.pem", "secrets.yaml", "credentials.json", "api_token.txt", ".ssh/", ".aws/", ".gnupg/", ".kube/", "junc_hidden/" };
                Check(h2.Accepted && c2.Committed && listed != null &&
                      listed.Contains("README.md") && listed.Contains("sub/") &&
                      mustOmit.All(x => !listed.Contains(x)),
                    "Q1 ReadOnly: list_dir includes safe entries and omits all secrets and reparse-point junctions");

                // grep_search matches safe code and skips secrets & binary files.
                session.SubmitDraft("d3", "grep_search", new Dictionary<string, object> { ["pattern"] = "greet", ["path"] = "." });
                var c3 = session.Finalize("d3", "grep_search", new Dictionary<string, object> { ["pattern"] = "greet", ["path"] = "." });
                var hits = c3.Output as object[];
                Check(c3.Committed && hits != null && hits.Length == 1 &&
                      ((IDictionary<string, object>)hits[0])["path"] as string == "sub/app.cs",
                    "Q1 ReadOnly: grep_search finds safe code matches and skips binary files");

                session.SubmitDraft("d3b", "grep_search", new Dictionary<string, object> { ["pattern"] = "do_not_leak_env", ["path"] = "." });
                var c3b = session.Finalize("d3b", "grep_search", new Dictionary<string, object> { ["pattern"] = "do_not_leak_env", ["path"] = "." });
                var secretHits = c3b.Output as object[];
                Check(c3b.Committed && secretHits != null && secretHits.Length == 0,
                    "Q1 ReadOnly: grep_search never leaks contents from secret files");

                // stat_file returns normalized metadata.
                session.SubmitDraft("d4", "stat_file", new Dictionary<string, object> { ["path"] = "README.md" });
                var c4 = session.Finalize("d4", "stat_file", new Dictionary<string, object> { ["path"] = "README.md" });
                var statMap = c4.Output as IDictionary<string, object>;
                Check(c4.Committed && statMap != null &&
                      Equals(statMap["is_file"], true) &&
                      (statMap["path"] as string) == "README.md",
                    "Q1 ReadOnly: stat_file commits with normalized forward-slash relative path");

                // read_file auto-redacts inline secrets in non-secret file.
                File.WriteAllText(Path.Combine(ws, "notes.txt"), "note=ok\nOPENAI_KEY=sk-proj-99998888777766665555\n", new UTF8Encoding(false));
                session.SubmitDraft("d5", "read_file", new Dictionary<string, object> { ["path"] = "notes.txt" });
                var c5 = session.Finalize("d5", "read_file", new Dictionary<string, object> { ["path"] = "notes.txt" });
                string notesOut = c5.Output as string ?? "";
                Check(c5.Committed && notesOut.Contains("note=ok") && !notesOut.Contains("sk-proj-99998888777766665555") && notesOut.Contains("[REDACTED_API_KEY]"),
                    "Q1 ReadOnly: read_file redacts inline API keys from non-secret workspace files");

                // Real git_status_ro + git_diff_ro (unstaged & staged) with secret stripping and secret value redaction.
                if (TryRunGitForQ1(ws, "init") &&
                    TryRunGitForQ1(ws, "add README.md fleet.env") &&
                    TryRunGitForQ1(ws, "commit -m init")) {
                    File.WriteAllText(Path.Combine(ws, "README.md"), "hello swan updated\n+API_KEY=diff_secret_value_abc\n", new UTF8Encoding(false));
                    File.WriteAllText(Path.Combine(ws, "fleet.env"), "FLEET_SECRET=NEW_LEAK_VALUE\n", new UTF8Encoding(false));

                    session.SubmitDraft("gs", "git_status_ro");
                    var cSt = session.Finalize("gs", "git_status_ro");
                    string stOut = cSt.Output as string ?? "";
                    Check(cSt.Committed && stOut.Contains("README.md") && !stOut.Contains("fleet.env") && !stOut.Contains(".env"),
                        "Q1 GitRO: git_status_ro shows safe file and hides secret files");

                    session.SubmitDraft("gd", "git_diff_ro");
                    var cDf = session.Finalize("gd", "git_diff_ro");
                    string dfOut = cDf.Output as string ?? "";
                    Check(cDf.Committed && dfOut.Contains("hello swan updated") &&
                          !dfOut.Contains("NEW_LEAK_VALUE") &&
                          !dfOut.Contains("diff_secret_value_abc") &&
                          dfOut.Contains("[REDACTED_SECRET_FILE]"),
                        "Q1 GitRO: git_diff_ro strips secret file sections and redacts inline secret assignments");

                    TryRunGitForQ1(ws, "add README.md");
                    session.SubmitDraft("gds", "git_diff_ro", new Dictionary<string, object> { ["staged"] = true });
                    var cDfs = session.Finalize("gds", "git_diff_ro", new Dictionary<string, object> { ["staged"] = true });
                    string dfsOut = cDfs.Output as string ?? "";
                    Check(cDfs.Committed && dfsOut.Contains("hello swan updated") && !dfsOut.Contains("diff_secret_value_abc"),
                        "Q1 GitRO: git_diff_ro staged=true works and keeps secrets redacted");
                }
            }
        } finally {
            SafeDeleteDir(parent);
        }
    }

    static void CheckTrackQ1CommitRollbackAndLimits()
    {
        string parent, outside;
        string ws = CreateTempQ1Workspace(out parent, out outside);
        try {
            File.WriteAllText(Path.Combine(ws, "a.txt"), "alpha\n", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(ws, "b.txt"), "bravo\n", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(ws, "drift.txt"), "v1\n", new UTF8Encoding(false));

            DateTimeOffset fakeNow = new DateTimeOffset(2027, 1, 2, 10, 0, 0, TimeSpan.Zero);
            using (var session = new SwanSpeculativeSession(ws, new SwanSpeculativeOptions {
                MaxOutputBytes = 512,
                MaxOutputLines = 10,
                DraftTtl = TimeSpan.FromSeconds(5),
                Clock = () => fakeNow
            })) {
                // Streaming chunks (incomplete -> complete -> commit) using tool_name/args shape.
                string rawJson = "{\"tool_name\":\"read_file\",\"args\":{\"path\":\"a.txt\"}}";
                Check(session.FeedStreamChunk("s1", rawJson.Substring(0, 15)) == null &&
                      session.FeedStreamChunk("s1", rawJson.Substring(15, 15)) == null,
                    "Q1 Stream: incomplete JSON chunks return null without dispatching");
                var h1 = session.FeedStreamChunk("s1", rawJson.Substring(30));
                Check(h1 != null && h1.Accepted && h1.PrefixSha256 == SwanSpeculativeToolGuard.Sha256Hex(rawJson),
                    "Q1 Stream: complete chunk dispatches with exact raw prefix SHA-256");

                var cOk = session.VerifyOrRollback("s1", new SwanToolCall("read_file", new Dictionary<string, object> { ["path"] = "a.txt" }, rawJson));
                Check(cOk.Committed && cOk.Status == SwanCommitStatus.Committed && (cOk.Output as string) == "alpha\n",
                    "Q1 Stream: exact SHA-256 and raw stream match commits cached result");

                // Replay / double finalize rejected cleanly.
                var cDup = session.VerifyOrRollback("s1", new SwanToolCall("read_file", new Dictionary<string, object> { ["path"] = "a.txt" }, rawJson));
                Check(!cDup.Committed && cDup.Output == null && cDup.Status == SwanCommitStatus.AlreadyFinalized,
                    "Q1 Rollback: double VerifyOrRollback rejects replay with AlreadyFinalized");

                // Standard name/arguments streaming shape also supported.
                string stdRaw = "{\"name\":\"read_file\",\"arguments\":{\"path\":\"b.txt\"}}";
                var hStd = session.FeedStreamChunk("sStd", stdRaw);
                var cStd = session.VerifyOrRollback("sStd", new SwanToolCall("read_file", new Dictionary<string, object> { ["path"] = "b.txt" }, stdRaw));
                Check(hStd != null && hStd.Accepted && cStd.Committed && (cStd.Output as string) == "bravo\n",
                    "Q1 Stream: supports OpenAI-style name/arguments JSON shape");

                // Duplicate JSON key & bare NaN rejected fail-closed.
                var hDupKey = session.FeedStreamChunk("sDup", "{\"tool_name\":\"read_file\",\"args\":{\"path\":\"a.txt\",\"path\":\"b.txt\"}}");
                Check(hDupKey != null && !hDupKey.Accepted && hDupKey.ReasonCode == "duplicate_json_key",
                    "Q1 Stream: rejects duplicate JSON keys fail-closed");
                var hBareNan = session.FeedStreamChunk("sNan", "{\"tool_name\":\"read_file\",\"args\":{\"path\":\"a.txt\",\"start_line\":NaN}}");
                Check(hBareNan != null && !hBareNan.Accepted,
                    "Q1 Stream: rejects bare NaN JSON token fail-closed");

                // Tool name mismatch rollback.
                session.SubmitDraft("s2", "read_file", new Dictionary<string, object> { ["path"] = "a.txt" });
                var cName = session.VerifyOrRollback("s2", new SwanToolCall("stat_file", new Dictionary<string, object> { ["path"] = "a.txt" }));
                Check(!cName.Committed && cName.Output == null && cName.Status == SwanCommitStatus.ToolNameMismatch,
                    "Q1 Rollback: tool name mismatch rolls back with ToolNameMismatch and null output");

                // Argument drift rollback.
                session.SubmitDraft("s3", "read_file", new Dictionary<string, object> { ["path"] = "a.txt" });
                var cArg = session.VerifyOrRollback("s3", new SwanToolCall("read_file", new Dictionary<string, object> { ["path"] = "b.txt" }));
                Check(!cArg.Committed && cArg.Output == null && cArg.Status == SwanCommitStatus.ArgumentDrift,
                    "Q1 Rollback: single-arg drift rolls back with ArgumentDrift and null output");

                // Raw prefix hash mismatch rollback even when args deserialize equally.
                session.FeedStreamChunk("s4", rawJson);
                string altRaw = "{ \"tool_name\": \"read_file\", \"args\": { \"path\": \"a.txt\" } }";
                var cPre = session.VerifyOrRollback("s4", new SwanToolCall("read_file", new Dictionary<string, object> { ["path"] = "a.txt" }, altRaw));
                Check(!cPre.Committed && cPre.Output == null && cPre.Status == SwanCommitStatus.ArgumentDrift &&
                      cPre.DiscardedReason == "prefix_hash_mismatch",
                    "Q1 Rollback: raw stream prefix SHA-256 mismatch rolls back cleanly");

                // Trailing mutation after dispatch aborts.
                session.FeedStreamChunk("s5", rawJson);
                var hMut = session.FeedStreamChunk("s5", "EXTRA");
                var cMut = session.VerifyOrRollback("s5", new SwanToolCall("read_file", new Dictionary<string, object> { ["path"] = "a.txt" }));
                Check(hMut != null && !hMut.Accepted && hMut.ReasonCode == "stream_mutated_after_dispatch" &&
                      !cMut.Committed && cMut.Output == null && cMut.Status == SwanCommitStatus.Aborted,
                    "Q1 Rollback: trailing stream mutation after dispatch aborts speculation");

                // Escalation from valid read draft to forbidden write_file fails closed.
                session.SubmitDraft("s6", "read_file", new Dictionary<string, object> { ["path"] = "a.txt" });
                var cEsc = session.VerifyOrRollback("s6", new SwanToolCall("write_file", new Dictionary<string, object> { ["path"] = "a.txt" }));
                Check(!cEsc.Committed && cEsc.Output == null && cEsc.Status == SwanCommitStatus.PolicyBlocked,
                    "Q1 Rollback: final call escalating to write_file rolls back with PolicyBlocked");

                // Unknown draft ID.
                var cMiss = session.VerifyOrRollback("missing-id", new SwanToolCall("read_file", new Dictionary<string, object> { ["path"] = "a.txt" }));
                Check(!cMiss.Committed && cMiss.Output == null && cMiss.Status == SwanCommitStatus.UnknownDraft,
                    "Q1 Rollback: unknown draft ID returns UnknownDraft");

                // TTL expiration rollback via injectable clock.
                session.SubmitDraft("sExp", "read_file", new Dictionary<string, object> { ["path"] = "a.txt" });
                fakeNow = fakeNow.AddSeconds(6);
                var cExp = session.VerifyOrRollback("sExp", new SwanToolCall("read_file", new Dictionary<string, object> { ["path"] = "a.txt" }));
                Check(!cExp.Committed && cExp.Output == null && cExp.Status == SwanCommitStatus.Expired,
                    "Q1 Rollback: expired draft rolls back cleanly with Expired");

                // Workspace snapshot drift rollback when file changes between draft & verify.
                session.SubmitDraft("sDrift", "read_file", new Dictionary<string, object> { ["path"] = "drift.txt" });
                File.WriteAllText(Path.Combine(ws, "drift.txt"), "v2_longer_modified_content\n", new UTF8Encoding(false));
                var cDrift = session.VerifyOrRollback("sDrift", new SwanToolCall("read_file", new Dictionary<string, object> { ["path"] = "drift.txt" }));
                Check(!cDrift.Committed && cDrift.Output == null && cDrift.Status == SwanCommitStatus.WorkspaceDrift,
                    "Q1 Rollback: detects modified workspace file and rolls back with WorkspaceDrift");
            }

            // Output byte cap (UTF-8 safe) and line cap truncation.
            using (var capSession = new SwanSpeculativeSession(ws, new SwanSpeculativeOptions {
                MaxOutputBytes = 128,
                MaxOutputLines = 5
            })) {
                capSession.SubmitDraft("big1", "read_file", new Dictionary<string, object> { ["path"] = "big.txt" });
                var cBig = capSession.Finalize("big1", "read_file", new Dictionary<string, object> { ["path"] = "big.txt" });
                Check(cBig.Committed && cBig.Truncated && cBig.OutputBytes <= 128 &&
                      Encoding.UTF8.GetByteCount(cBig.Output as string ?? "") <= 128,
                    "Q1 Limits: enforces MaxOutputBytes truncation safely");

                capSession.SubmitDraft("ln1", "read_file", new Dictionary<string, object> { ["path"] = "lines.txt" });
                var cLn = capSession.Finalize("ln1", "read_file", new Dictionary<string, object> { ["path"] = "lines.txt" });
                string[] gotLines = SwanSpeculativeToolGuard.SplitLinesKeepEnds(cLn.Output as string ?? "");
                Check(cLn.Committed && cLn.Truncated && gotLines.Length == 5,
                    "Q1 Limits: enforces MaxOutputLines truncation safely");
            }

            // Hook rejected on non-allowlisted tool name.
            Check(ExpectSwanPolicy(() => {
                using (new SwanSpeculativeSession(ws, new SwanSpeculativeOptions {
                    ToolHooks = new Dictionary<string, Func<IDictionary<string, object>, CancellationToken, object>> {
                        ["write_file"] = (_, __) => "bad"
                    }
                })) { }
            }, "blocked_mutating_or_dangerous_tool"),
                "Q1 Limits: rejects ToolHooks registered against non-allowlisted tool names");

            // Abort cancels in-flight execution cooperatively.
            var started = new ManualResetEventSlim(false);
            var sawCancel = new ManualResetEventSlim(false);
            using (var abortSession = new SwanSpeculativeSession(ws, new SwanSpeculativeOptions {
                ToolHooks = new Dictionary<string, Func<IDictionary<string, object>, CancellationToken, object>> {
                    ["read_file"] = (_, ct) => {
                        started.Set();
                        if (ct.WaitHandle.WaitOne(2000)) { sawCancel.Set(); return "discard"; }
                        return "late";
                    }
                }
            })) {
                var hAb = abortSession.SubmitDraft("ab1", "read_file", new Dictionary<string, object> { ["path"] = "a.txt" });
                bool didStart = started.Wait(1500);
                bool aborted = abortSession.AbortStream("ab1");
                bool cancelled = sawCancel.Wait(1500);
                var cAb = abortSession.Finalize("ab1", "read_file", new Dictionary<string, object> { ["path"] = "a.txt" });
                Check(hAb.Accepted && didStart && aborted && cancelled &&
                      !cAb.Committed && cAb.Output == null && cAb.Status == SwanCommitStatus.Aborted,
                    "Q1 Limits: AbortStream cancels in-flight speculative work cooperatively");
            }

            // Timeout enforcement.
            var toCancel = new ManualResetEventSlim(false);
            using (var toSession = new SwanSpeculativeSession(ws, new SwanSpeculativeOptions {
                DefaultTimeout = TimeSpan.FromMilliseconds(80),
                ToolHooks = new Dictionary<string, Func<IDictionary<string, object>, CancellationToken, object>> {
                    ["read_file"] = (_, ct) => {
                        if (ct.WaitHandle.WaitOne(2000)) toCancel.Set();
                        return "too_slow";
                    }
                }
            })) {
                toSession.SubmitDraft("t1", "read_file", new Dictionary<string, object> { ["path"] = "a.txt" });
                var cTo = toSession.Finalize("t1", "read_file", new Dictionary<string, object> { ["path"] = "a.txt" });
                Check(!cTo.Committed && cTo.Output == null && cTo.Status == SwanCommitStatus.TimedOut && toCancel.Wait(1500),
                    "Q1 Limits: enforces per-draft timeout and triggers cooperative cancellation");
            }

            // Bounded LRU cache entry & byte caps.
            using (var cacheSession = new SwanSpeculativeSession(ws, new SwanSpeculativeOptions {
                MaxOutputBytes = 200,
                MaxCacheEntries = 3,
                MaxCacheBytes = 350,
                MaxInFlight = 8
            })) {
                for (int i = 0; i < 6; i++)
                    cacheSession.SubmitDraft("c" + i, "read_file", new Dictionary<string, object> { ["path"] = "big.txt" });
                Thread.Sleep(150);
                Check(cacheSession.CacheEntryCount <= 3 && cacheSession.CachedBytes <= 350,
                    "Q1 Limits: enforces LRU MaxCacheEntries and MaxCacheBytes bounds");
            }

            // Bounded worker concurrency and MaxInFlight cap.
            var gate = new ManualResetEventSlim(false);
            var twoStarted = new ManualResetEventSlim(false);
            int startedCount = 0;
            using (var concSession = new SwanSpeculativeSession(ws, new SwanSpeculativeOptions {
                MaxWorkers = 2,
                MaxInFlight = 3,
                DefaultTimeout = TimeSpan.FromSeconds(2),
                ToolHooks = new Dictionary<string, Func<IDictionary<string, object>, CancellationToken, object>> {
                    ["read_file"] = (_, ct) => {
                        if (Interlocked.Increment(ref startedCount) == 2) twoStarted.Set();
                        gate.Wait(2000);
                        return "ok";
                    }
                }
            })) {
                var hw1 = concSession.SubmitDraft("w1", "read_file", new Dictionary<string, object> { ["path"] = "a.txt" });
                var hw2 = concSession.SubmitDraft("w2", "read_file", new Dictionary<string, object> { ["path"] = "a.txt" });
                bool reachedTwo = twoStarted.Wait(1500);
                var hw3 = concSession.SubmitDraft("w3", "read_file", new Dictionary<string, object> { ["path"] = "a.txt" });
                var hw4 = concSession.SubmitDraft("w4", "read_file", new Dictionary<string, object> { ["path"] = "a.txt" });
                gate.Set();
                var cw1 = concSession.Finalize("w1", "read_file", new Dictionary<string, object> { ["path"] = "a.txt" });
                var cw2 = concSession.Finalize("w2", "read_file", new Dictionary<string, object> { ["path"] = "a.txt" });
                var cw3 = concSession.Finalize("w3", "read_file", new Dictionary<string, object> { ["path"] = "a.txt" });
                Check(hw1.Accepted && hw2.Accepted && reachedTwo && hw3.Accepted &&
                      !hw4.Accepted && hw4.ReasonCode == "in_flight_cap_reached" &&
                      cw1.Committed && cw2.Committed && cw3.Committed &&
                      concSession.PeakActiveWorkers <= 2,
                    "Q1 Limits: enforces MaxWorkers concurrency and MaxInFlight admission cap");
            }
        } finally {
            SafeDeleteDir(parent);
        }
    }

    static void CheckTrackQ1LatencySimulator()
    {
        Check(SwanPaperAnchor.Source.Contains("2612.00940") &&
              SwanPaperAnchor.SweBenchVerifiedWaitHiddenPct == 85.7 &&
              SwanPaperAnchor.GaiaWaitHiddenPct == 67.2 &&
              SwanPaperAnchor.BirdWaitHiddenPct == 29.5 &&
              SwanPaperAnchor.SporkSpeedupRange == "1.5-3.4x" &&
              SwanPaperAnchor.TheoreticalE2ELatencyReductionPct == 70.0,
            "Q1 Anchor: matches verified arXiv:2612.00940 SWAN paper anchors");

        var results = SwanSpeculativeToolGuard.DefaultSimProfiles
            .Select(SwanSpeculativeToolGuard.SimulateLatencyHiding)
            .ToDictionary(r => r.ProfileName, StringComparer.Ordinal);
        Check(results.Count == 4 &&
              results.Values.All(r => r.AssumptionTag == "[MODEL_ASSUMPTION]" && r.Note.Contains("[MODEL_ASSUMPTION]")) &&
              results["interactive_code_review_high_hit"].WaitHiddenPct > results["swe_bench_heavy_read_exact_match"].WaitHiddenPct &&
              results["swe_bench_heavy_read_exact_match"].WaitHiddenPct > results["mixed_edit_and_read_agent"].WaitHiddenPct &&
              results["mixed_edit_and_read_agent"].WaitHiddenPct > results["volatile_draft_low_hit"].WaitHiddenPct,
            "Q1 Sim: ranks default profiles monotonically and tags every result [MODEL_ASSUMPTION]");

        var zeroRo = SwanSpeculativeToolGuard.SimulateLatencyHiding(new SwanTurnProfile("zero", 0.0, 1.0, 200.0, 50.0));
        var ideal = SwanSpeculativeToolGuard.SimulateLatencyHiding(new SwanTurnProfile("ideal", 1.0, 1.0, 200.0, 50.0));
        var allMiss = SwanSpeculativeToolGuard.SimulateLatencyHiding(new SwanTurnProfile("miss", 1.0, 0.0, 200.0, 20.0, 5.0));
        Check(zeroRo.WaitHiddenPct == 0.0 && ideal.WaitHiddenPct == 100.0 && allMiss.WaitHiddenPct < 0.0,
            "Q1 Sim: handles 0% read-only, 100% ideal hit, and negative all-miss overhead honestly");
    }
}
