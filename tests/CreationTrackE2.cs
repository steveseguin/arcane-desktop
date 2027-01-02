using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Smoke
{
    sealed class MockHttpHandler : HttpMessageHandler
    {
        readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler;
        internal MockHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            this.handler = handler;
        }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => handler(request, cancellationToken);
    }

    static byte[] BuildMinimalPe32PlusWithExports(string[] names)
    {
        byte[] buf = new byte[0x600];
        buf[0] = (byte)'M'; buf[1] = (byte)'Z';
        BitConverter.GetBytes((uint)0x80).CopyTo(buf, 0x3C);
        int peOff = 0x80;
        buf[peOff] = (byte)'P'; buf[peOff + 1] = (byte)'E';
        BitConverter.GetBytes((ushort)1).CopyTo(buf, peOff + 6);     // NumberOfSections
        BitConverter.GetBytes((ushort)0xF0).CopyTo(buf, peOff + 20); // SizeOfOptionalHeader
        int optOff = peOff + 24;
        BitConverter.GetBytes((ushort)0x20B).CopyTo(buf, optOff);    // PE32+
        uint secRva = 0x1000, secRaw = 0x200;
        BitConverter.GetBytes(secRva).CopyTo(buf, optOff + 112);     // Export table RVA
        BitConverter.GetBytes((uint)0x200).CopyTo(buf, optOff + 116);
        int secHdr = optOff + 0xF0;
        Encoding.ASCII.GetBytes(".edata").CopyTo(buf, secHdr);
        BitConverter.GetBytes((uint)0x400).CopyTo(buf, secHdr + 8);
        BitConverter.GetBytes(secRva).CopyTo(buf, secHdr + 12);
        BitConverter.GetBytes((uint)0x400).CopyTo(buf, secHdr + 16);
        BitConverter.GetBytes(secRaw).CopyTo(buf, secHdr + 20);
        int namesTableOff = (int)secRaw + 0x40;
        uint namesTableRva = secRva + 0x40;
        BitConverter.GetBytes((uint)names.Length).CopyTo(buf, (int)secRaw + 24);
        BitConverter.GetBytes(namesTableRva).CopyTo(buf, (int)secRaw + 32);
        int cursor = namesTableOff + 4 * names.Length;
        for (int i = 0; i < names.Length; i++) {
            uint nameRva = secRva + (uint)(cursor - (int)secRaw);
            BitConverter.GetBytes(nameRva).CopyTo(buf, namesTableOff + 4 * i);
            byte[] enc = Encoding.ASCII.GetBytes(names[i]);
            Array.Copy(enc, 0, buf, cursor, enc.Length);
            buf[cursor + enc.Length] = 0;
            cursor += enc.Length + 1;
        }
        return buf;
    }

    static void WriteGgufString(Stream s, string value)
    {
        byte[] raw = Encoding.UTF8.GetBytes(value);
        byte[] len = BitConverter.GetBytes((ulong)raw.Length);
        s.Write(len, 0, 8);
        s.Write(raw, 0, raw.Length);
    }

    static byte[] BuildSyntheticGguf(
        string magic = "GGUF",
        uint version = 3,
        Action<MemoryStream> writeKvs = null,
        ulong kvCount = 0,
        Tuple<string, ulong[], uint, ulong, byte[]>[] tensors = null,
        int alignment = 32,
        ulong? tensorCountOverride = null,
        ulong? kvCountOverride = null,
        byte[] trailingBytes = null,
        bool padToAlignment = true)
    {
        var ms = new MemoryStream();
        byte[] m = Encoding.ASCII.GetBytes(magic);
        ms.Write(m, 0, m.Length);
        var tlist = tensors ?? Array.Empty<Tuple<string, ulong[], uint, ulong, byte[]>>();
        ms.Write(BitConverter.GetBytes(version), 0, 4);
        ms.Write(BitConverter.GetBytes(tensorCountOverride ?? (ulong)tlist.Length), 0, 8);
        ms.Write(BitConverter.GetBytes(kvCountOverride ?? kvCount), 0, 8);
        writeKvs?.Invoke(ms);
        foreach (var t in tlist) {
            WriteGgufString(ms, t.Item1);
            ms.Write(BitConverter.GetBytes((uint)t.Item2.Length), 0, 4);
            foreach (ulong d in t.Item2) ms.Write(BitConverter.GetBytes(d), 0, 8);
            ms.Write(BitConverter.GetBytes(t.Item3), 0, 4);
            ms.Write(BitConverter.GetBytes(t.Item4), 0, 8);
        }
        if (tlist.Length > 0) {
            if (padToAlignment) {
                long aligned = ((ms.Position + alignment - 1) / alignment) * alignment;
                while (ms.Position < aligned) ms.WriteByte(0);
            }
            long dataStart = ms.Position;
            foreach (var t in tlist) {
                long target = dataStart + (long)t.Item4;
                while (ms.Position < target) ms.WriteByte(0);
                ms.Write(t.Item5, 0, t.Item5.Length);
            }
        }
        if (trailingBytes != null && trailingBytes.Length > 0)
            ms.Write(trailingBytes, 0, trailingBytes.Length);
        return ms.ToArray();
    }

    static void WriteKvString(MemoryStream ms, string key, string val)
    {
        WriteGgufString(ms, key);
        ms.Write(BitConverter.GetBytes((uint)8), 0, 4);
        WriteGgufString(ms, val);
    }

    static void WriteKvU32(MemoryStream ms, string key, uint val)
    {
        WriteGgufString(ms, key);
        ms.Write(BitConverter.GetBytes((uint)4), 0, 4);
        ms.Write(BitConverter.GetBytes(val), 0, 4);
    }

    static void WriteKvStringArray(MemoryStream ms, string key, string[] items)
    {
        WriteGgufString(ms, key);
        ms.Write(BitConverter.GetBytes((uint)9), 0, 4);
        ms.Write(BitConverter.GetBytes((uint)8), 0, 4);
        ms.Write(BitConverter.GetBytes((ulong)items.Length), 0, 8);
        foreach (string item in items) WriteGgufString(ms, item);
    }

    static void WriteKvI32Array(MemoryStream ms, string key, int[] items)
    {
        WriteGgufString(ms, key);
        ms.Write(BitConverter.GetBytes((uint)9), 0, 4);
        ms.Write(BitConverter.GetBytes((uint)5), 0, 4);
        ms.Write(BitConverter.GetBytes((ulong)items.Length), 0, 8);
        foreach (int item in items) ms.Write(BitConverter.GetBytes(item), 0, 4);
    }

    // Minimal test-only RFC 8032 Ed25519 signer (used to generate valid manifest signatures after verifying it matches RFC 8032 Vectors 1-3).
    static class Ed25519TestSigner
    {
        static readonly long[] Gf0 = new long[16], Gf1 = { 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
        static readonly long[] D2 = { 0xf159, 0x26b2, 0x9b94, 0xebd6, 0xb156, 0x8283, 0x149a, 0x00e0, 0xd130, 0xeef3, 0x80f2, 0x198e, 0xfce7, 0x56df, 0xd9dc, 0x2406 };
        static readonly long[] BaseX = { 0xd51a, 0x8f25, 0x2d60, 0xc956, 0xa7b2, 0x9525, 0xc760, 0x692c, 0xdc5c, 0xfdd6, 0xe231, 0xc0a4, 0x53fe, 0xcd6e, 0x36d3, 0x2169 };
        static readonly long[] BaseY = { 0x6658, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666 };
        static readonly ulong[] L64 = { 0xed, 0xd3, 0xf5, 0x5c, 0x1a, 0x63, 0x12, 0x58, 0xd6, 0x9c, 0xf7, 0xa2, 0xde, 0xf9, 0xde, 0x14, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x10 };

        static void Car(long[] o) { for (int i = 0; i < 16; i++) { o[i] += 65536L; long c = o[i] >> 16; if (i < 15) o[i + 1] += c - 1; else o[0] += 38 * (c - 1); o[i] -= c << 16; } }
        static void Sel(long[] p, long[] q, long b) { long c = ~(b - 1); for (int i = 0; i < 16; i++) { long t = c & (p[i] ^ q[i]); p[i] ^= t; q[i] ^= t; } }
        static void Add(long[] o, long[] a, long[] b) { for (int i = 0; i < 16; i++) o[i] = a[i] + b[i]; }
        static void Sub(long[] o, long[] a, long[] b) { for (int i = 0; i < 16; i++) o[i] = a[i] - b[i]; }
        static void Mul(long[] o, long[] a, long[] b) {
            long[] t = new long[31];
            for (int i = 0; i < 16; i++) for (int j = 0; j < 16; j++) t[i + j] += a[i] * b[j];
            for (int i = 0; i < 15; i++) t[i] += 38 * t[i + 16];
            Array.Copy(t, 0, o, 0, 16); Car(o); Car(o);
        }
        static void Inv(long[] o, long[] inp) {
            long[] c = new long[16]; Array.Copy(inp, c, 16);
            for (int a = 253; a >= 0; a--) { Mul(c, c, c); if (a != 2 && a != 4) Mul(c, c, inp); }
            Array.Copy(c, o, 16);
        }
        static void PackGf(byte[] o, long[] n) {
            long[] m = new long[16], t = new long[16]; Array.Copy(n, t, 16); Car(t); Car(t); Car(t);
            for (int j = 0; j < 2; j++) {
                m[0] = t[0] - 0xffed;
                for (int i = 1; i < 15; i++) { m[i] = t[i] - 0xffff - ((m[i - 1] >> 16) & 1); m[i - 1] &= 0xffff; }
                m[15] = t[15] - 0x7fff - ((m[14] >> 16) & 1);
                long b = (m[15] >> 16) & 1; m[14] &= 0xffff; Sel(t, m, 1 - b);
            }
            for (int i = 0; i < 16; i++) { o[2 * i] = (byte)(t[i] & 0xff); o[2 * i + 1] = (byte)(t[i] >> 8); }
        }
        static void PAdd(long[][] p, long[][] q) {
            long[] a = new long[16], b = new long[16], c = new long[16], d = new long[16], t = new long[16], e = new long[16], f = new long[16], g = new long[16], h = new long[16];
            Sub(a, p[1], p[0]); Sub(t, q[1], q[0]); Mul(a, a, t);
            Add(b, p[0], p[1]); Add(t, q[0], q[1]); Mul(b, b, t);
            Mul(c, p[3], q[3]); Mul(c, c, D2); Mul(d, p[2], q[2]); Add(d, d, d);
            Sub(e, b, a); Sub(f, d, c); Add(g, d, c); Add(h, b, a);
            Mul(p[0], e, f); Mul(p[1], h, g); Mul(p[2], g, f); Mul(p[3], e, h);
        }
        static byte[] ScalarBasePack(byte[] s) {
            long[][] p = { new long[16], new long[16], new long[16], new long[16] };
            long[][] q = { new long[16], new long[16], new long[16], new long[16] };
            Array.Copy(Gf1, p[1], 16); Array.Copy(Gf1, p[2], 16);
            Array.Copy(BaseX, q[0], 16); Array.Copy(BaseY, q[1], 16); Array.Copy(Gf1, q[2], 16); Mul(q[3], BaseX, BaseY);
            for (int i = 255; i >= 0; i--) {
                long b = (s[i / 8] >> (i & 7)) & 1;
                for (int k = 0; k < 4; k++) Sel(p[k], q[k], b);
                PAdd(q, p); PAdd(p, p);
                for (int k = 0; k < 4; k++) Sel(p[k], q[k], b);
            }
            long[] tx = new long[16], ty = new long[16], zi = new long[16];
            Inv(zi, p[2]); Mul(tx, p[0], zi); Mul(ty, p[1], zi);
            byte[] r = new byte[32], bx = new byte[32];
            PackGf(r, ty); PackGf(bx, tx);
            r[31] ^= (byte)((bx[0] & 1) << 7);
            return r;
        }
        static byte[] ModL(long[] x) {
            for (int i = 63; i >= 32; i--) {
                long carry = 0;
                for (int j = i - 32; j < i - 12; j++) {
                    x[j] += carry - 16 * x[i] * (long)L64[j - (i - 32)];
                    carry = (x[j] + 128) >> 8; x[j] -= carry << 8;
                }
                x[i - 12] += carry; x[i] = 0;
            }
            long c = 0;
            for (int j = 0; j < 32; j++) { x[j] += c - (x[31] >> 4) * (long)L64[j]; c = x[j] >> 8; x[j] &= 255; }
            for (int j = 0; j < 32; j++) x[j] -= c * (long)L64[j];
            byte[] o = new byte[32];
            for (int i = 0; i < 32; i++) { x[i + 1] += x[i] >> 8; o[i] = (byte)(x[i] & 255); }
            return o;
        }
        static byte[] ModLBytes(byte[] h) { long[] x = new long[64]; for (int i = 0; i < 64; i++) x[i] = h[i]; return ModL(x); }
        internal static byte[] Sign(byte[] seed32, byte[] message, out byte[] publicKey)
        {
            using (var sha = SHA512.Create()) {
                byte[] d = sha.ComputeHash(seed32);
                d[0] &= 248; d[31] &= 127; d[31] |= 64;
                byte[] a = new byte[32]; Array.Copy(d, 0, a, 0, 32);
                publicKey = ScalarBasePack(a);
                byte[] rIn = new byte[32 + message.Length];
                Array.Copy(d, 32, rIn, 0, 32);
                Array.Copy(message, 0, rIn, 32, message.Length);
                byte[] r = ModLBytes(sha.ComputeHash(rIn));
                byte[] R = ScalarBasePack(r);
                byte[] kIn = new byte[64 + message.Length];
                Array.Copy(R, 0, kIn, 0, 32);
                Array.Copy(publicKey, 0, kIn, 32, 32);
                Array.Copy(message, 0, kIn, 64, message.Length);
                byte[] h = ModLBytes(sha.ComputeHash(kIn));
                long[] x = new long[64];
                for (int i = 0; i < 32; i++) x[i] = r[i];
                for (int i = 0; i < 32; i++) for (int j = 0; j < 32; j++) x[i + j] += h[i] * (long)a[j];
                byte[] S = ModL(x);
                byte[] sig = new byte[64];
                Array.Copy(R, 0, sig, 0, 32);
                Array.Copy(S, 0, sig, 32, 32);
                return sig;
            }
        }
    }

    static async Task CheckTrackE2Backend()
    {
        // ===================================================================
        // 1. IFitCheckerService / FitCheckerService
        // ===================================================================
        IFitCheckerService fitSvc = new FitCheckerService();
        var fitReq = new FitCheckRequest {
            VramMb = 20000, VmmReservedVaMb = 4096, HpcBudgetMb = 1024,
            Slots = 2, Ctx = 8192, Kv = "q8_0", GpuVramMb = 32768,
            CommitLimitMb = 65536, CommitAvailMb = 50000, PhysTotalMb = 65536
        };
        int expectedCommit = (int)ArcaneOnboardingService.ComputeDellT2RequiredCommitMiB(20000, 4096, 1024);
        var fitLocal = fitSvc.EvaluateLocal(fitReq);
        Check(fitLocal.Fit == "ok" &&
            fitLocal.Source == "local_heuristic" &&
            fitLocal.RequiredCommitMb == expectedCommit &&
            expectedCommit == 26386 &&
            fitLocal.Formula == "ceil(1.011*(vram+vmm_reserved_va)+hpc_budget+1000)",
            "E2 FitChecker: EvaluateLocal matches Dell T2 R6 formula via ComputeDellT2RequiredCommitMiB");

        var qwen35Balanced = fitSvc.EvaluateLocal(new FitCheckRequest {
            Model = "qwen3.5-9b", VramMb = 12000, Kv = "f16", Mode = "balanced",
            GpuVramMb = 32768, CommitLimitMb = 65536, CommitAvailMb = 50000
        });
        var qwen35Q8Lossless = fitSvc.EvaluateLocal(new FitCheckRequest {
            Model = "qwen3.5-9b", VramMb = 12000, Kv = "q8_0", Mode = "lossless",
            GpuVramMb = 32768, CommitLimitMb = 65536, CommitAvailMb = 50000
        });
        var qwen35Clean = fitSvc.EvaluateLocal(new FitCheckRequest {
            Model = "qwen3.5-9b", VramMb = 12000, Kv = "f16", Mode = "lossless",
            GpuVramMb = 32768, CommitLimitMb = 65536, CommitAvailMb = 50000
        });
        Check(qwen35Balanced.HasAdvisory("QWEN35_BALANCED_SLOWDOWN") &&
            qwen35Balanced.Advisories.Any(a => a.Message.Contains("2.33x")) &&
            qwen35Q8Lossless.HasAdvisory("QWEN35_BALANCED_SLOWDOWN") &&
            qwen35Q8Lossless.Advisories.Any(a => a.Message.Contains("forces mode=balanced")) &&
            !qwen35Clean.HasAdvisory("QWEN35_BALANCED_SLOWDOWN"),
            "E2 FitChecker: Qwen3.5 --mode balanced 2.33x advisory and q8_0-forces-balanced rule");

        var multi4x8 = fitSvc.EvaluateLocal(new FitCheckRequest {
            VramMb = 16000, Slots = 4, Ctx = 8192, Kv = "f16",
            GpuVramMb = 32768, CommitLimitMb = 65536, CommitAvailMb = 50000
        });
        var multi4x32 = fitSvc.EvaluateLocal(new FitCheckRequest {
            VramMb = 16000, Slots = 4, Ctx = 32768, Kv = "f16",
            GpuVramMb = 32768, CommitLimitMb = 65536, CommitAvailMb = 50000
        });
        var commitShort = fitSvc.EvaluateLocal(new FitCheckRequest {
            VramMb = 24000, VmmReservedVaMb = 2000, HpcBudgetMb = 1024,
            GpuVramMb = 32768, CommitLimitMb = 27000, CommitAvailMb = 20000, PhysTotalMb = 16384
        });
        var commitAvailWarn = fitSvc.EvaluateLocal(new FitCheckRequest {
            VramMb = 24000, VmmReservedVaMb = 2000, HpcBudgetMb = 1024,
            GpuVramMb = 32768, CommitLimitMb = 40000, CommitAvailMb = 20000, PhysTotalMb = 16384
        });
        Check(multi4x8.HasAdvisory("MULTISLOT_LONG_CTX") &&
            multi4x8.Advisories.Any(a => a.Message.Contains("4x8K")) &&
            multi4x32.HasAdvisory("MULTISLOT_LONG_CTX") &&
            multi4x32.Advisories.Any(a => a.Message.Contains("4x32K")) &&
            commitShort.Fit == "no_fit" && commitShort.HasAdvisory("WDDM_COMMIT_EXCEEDS_LIMIT") &&
            commitAvailWarn.Fit == "warn" && commitAvailWarn.HasAdvisory("WDDM_COMMIT_EXCEEDS_AVAIL"),
            "E2 FitChecker: 4x8K / 4x32K multi-slot and Win11 WDDM commit headroom advisories");

        string serverFitJson = Json.Write(new {
            @object = "hardware_fit",
            fit = "ok",
            gpu_vram_mb = 32768,
            required_vram_mb = 12000,
            vmm_reserved_va_mb = 0,
            hpc_budget_mb = 1024,
            required_commit_mb = 14156,
            commit_limit_mb = 65536,
            commit_avail_mb = 50000,
            formula = "ceil(1.011*(vram+vmm_reserved_va)+hpc_budget+1000)",
            slots = 4,
            ctx = 8192,
            kv = "q8_0",
            mode = "lossless",
            model = "qwen3.5-9b",
            warnings = new[] { "server warning" },
            remediation = new string[0]
        });
        string capturedQuery = null;
        var mockFitOk = new FitCheckerService(new MockHttpHandler((req, ct) => {
            capturedQuery = req.RequestUri.PathAndQuery;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new StringContent(serverFitJson, Encoding.UTF8, "application/json")
            });
        }));
        var serverRes = await mockFitOk.CheckFitWithFallbackAsync(new Uri("http://127.0.0.1:8001"), new FitCheckRequest {
            Model = "qwen3.5-9b", VramMb = 12000, Slots = 4, Ctx = 8192, Kv = "q8_0", Mode = "lossless"
        });
        Check(serverRes.Source == "server" &&
            capturedQuery != null && capturedQuery.StartsWith("/v1/fit?", StringComparison.Ordinal) &&
            serverRes.HasAdvisory("QWEN35_BALANCED_SLOWDOWN") &&
            serverRes.HasAdvisory("MULTISLOT_LONG_CTX"),
            "E2 FitChecker: GET /v1/fit client parses response and attaches structured advisories");

        var mockFitFail = new FitCheckerService(new MockHttpHandler((req, ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) {
                Content = new StringContent("unavailable", Encoding.UTF8, "text/plain")
            })));
        var fallbackRes = await mockFitFail.CheckFitWithFallbackAsync(new Uri("http://127.0.0.1:8001"), fitReq);
        Check(fallbackRes.Source == "local_heuristic" && !string.IsNullOrEmpty(fallbackRes.RawError) && fallbackRes.RequiredCommitMb == expectedCommit,
            "E2 FitChecker: falls back cleanly to local heuristic when /v1/fit returns HTTP 503");

        bool rejectedNonLoopback = false;
        try { await mockFitOk.CheckFitAsync(new Uri("http://example.com:8001"), fitReq); }
        catch (ArgumentException) { rejectedNonLoopback = true; }
        bool rejectedNan = false;
        try { fitSvc.ParseFitResponseJson("{\"object\":\"hardware_fit\",\"fit\":\"ok\",\"gpu_vram_mb\":NaN}"); }
        catch (InvalidDataException) { rejectedNan = true; }
        Check(rejectedNonLoopback && rejectedNan,
            "E2 FitChecker: rejects non-loopback HTTP origin and NaN JSON tokens");

        // Track H3: R8C-2 host-mapped PLE / Engram VRAM separation (Dell T2 Agent-Venus-35BA3B 32.77 GiB / 9.3 GiB PLE)
        double venusTotalMiB = 32.77 * 1024.0;
        double venusPleMiB = 9.3 * 1024.0;
        var venusHost = fitSvc.EvaluateLocal(new FitCheckRequest {
            Model = "Agent-Venus-35BA3B", VramMb = venusTotalMiB, HostMappedPleMiB = venusPleMiB,
            PleVramMode = "host", HpcBudgetMb = 1024, GpuVramMb = 32768,
            CommitLimitMb = 65536, CommitAvailMb = 50000, PhysTotalMb = 65536
        });
        var venusPartial = fitSvc.EvaluateLocal(new FitCheckRequest {
            Model = "Agent-Venus-35BA3B", VramMb = venusTotalMiB, HostMappedPleMiB = venusPleMiB,
            PleVramMode = "partial", HpcBudgetMb = 1024, GpuVramMb = 32768,
            CommitLimitMb = 65536, CommitAvailMb = 50000, PhysTotalMb = 65536
        });
        var venusFull = fitSvc.EvaluateLocal(new FitCheckRequest {
            Model = "Agent-Venus-35BA3B", VramMb = venusTotalMiB, HostMappedPleMiB = venusPleMiB,
            PleVramMode = "full", HpcBudgetMb = 1024, GpuVramMb = 32768,
            CommitLimitMb = 65536, CommitAvailMb = 50000, PhysTotalMb = 65536
        });
        var venusDefaultInferred = fitSvc.EvaluateLocal(new FitCheckRequest {
            Model = "Agent-Venus-35BA3B-Q4_K_M.gguf", ModelGb = 32.77,
            HpcBudgetMb = 1024, Slots = 1, Ctx = 4096, Kv = "q8_0", GpuVramMb = 32768,
            CommitLimitMb = 65536, CommitAvailMb = 50000, PhysTotalMb = 65536
        });
        string capturedPleQuery = null;
        var mockPleFit = new FitCheckerService(new MockHttpHandler((req, ct) => {
            capturedPleQuery = req.RequestUri.PathAndQuery;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new StringContent(Json.Write(new {
                    @object = "hardware_fit",
                    fit = "ok",
                    gpu_vram_mb = 32768,
                    required_vram_mb = 24064,
                    vmm_reserved_va_mb = 0,
                    hpc_budget_mb = 1024,
                    required_commit_mb = 26353,
                    commit_limit_mb = 65536,
                    commit_avail_mb = 50000,
                    ple_vram = "partial",
                    host_mapped_ple_mib = 4761.6
                }), Encoding.UTF8, "application/json")
            });
        }));
        var pleServerRes = await mockPleFit.CheckFitAsync(new Uri("http://127.0.0.1:8001"), new FitCheckRequest {
            Model = "Agent-Venus-35BA3B", VramMb = venusTotalMiB, HostMappedPleMiB = venusPleMiB, PleVramMode = "partial"
        });
        Check(venusHost.Fits && venusHost.Fit == "ok" &&
            venusHost.PleVramMode == "host" && Math.Abs((venusHost.HostMappedPleMiB ?? 0) - venusPleMiB) < 0.01 &&
            Math.Abs(venusHost.RequiredVramMb / 1024.0 - 23.47) < 0.1 &&
            venusHost.RequiredCommitMb == (int)ArcaneOnboardingService.ComputeDellT2RequiredCommitMiB(venusHost.RequiredVramMb, 0, 1024) &&
            venusHost.RequiredCommitMb / 1024.0 >= 25.5 && venusHost.RequiredCommitMb / 1024.0 <= 26.8 &&
            venusPartial.Fits && venusPartial.PleVramMode == "partial" &&
            Math.Abs((venusPartial.HostMappedPleMiB ?? 0) - venusPleMiB * 0.5) < 0.01 &&
            venusPartial.RequiredVramMb > venusHost.RequiredVramMb && venusPartial.RequiredVramMb < venusFull.RequiredVramMb &&
            !venusFull.Fits && venusFull.Fit == "no_fit" && venusFull.HasAdvisory("VRAM_NO_FIT") &&
            venusFull.PleVramMode == "full" && venusFull.HostMappedPleMiB == 0.0 &&
            venusDefaultInferred.Fits && venusDefaultInferred.PleVramMode == "host" &&
            Math.Abs((venusDefaultInferred.HostMappedPleMiB ?? 0) - venusPleMiB) < 0.01 &&
            venusDefaultInferred.RequiredCommitMb / 1024.0 >= 26.0 && venusDefaultInferred.RequiredCommitMb / 1024.0 <= 27.5 &&
            capturedPleQuery != null && capturedPleQuery.Contains("ple_vram=partial") &&
            pleServerRes.PleVramMode == "partial" && Math.Abs((pleServerRes.HostMappedPleMiB ?? 0) - 4761.6) < 0.01,
            "H3 FitChecker: Agent-Venus-35BA3B 32.77 GiB (9.3 GiB PLE) host/partial/full VRAM separation, WDDM commit calibration, and ple_vram query param");

        // ===================================================================
        // 2. IDoctorProbeService / DoctorProbeService
        // ===================================================================
        byte[] peBytes = BuildMinimalPe32PlusWithExports(DoctorProbeService.RequiredL0Exports);
        string[] parsedExports = DoctorProbeService.ParsePeExports(peBytes);
        Check(parsedExports != null && parsedExports.SequenceEqual(DoctorProbeService.RequiredL0Exports),
            "E2 DoctorProbe: passive PE32+ export parser reads all 6 required Level Zero exports");

        Check(DoctorProbeService.ParseAspmAcPowerCfgOutput("    Current AC Power Setting Index: 0x00000002") == 2 &&
            DoctorProbeService.ParseAspmAcPowerCfgOutput("    Current AC Power Setting Index: 0x00000000") == 0,
            "E2 DoctorProbe: ParseAspmAcPowerCfgOutput parses 0x2 and 0x0");

        var docSvc = new DoctorProbeService();
        var badInputs = new DoctorProbeInputs {
            IsWindows = true,
            HasNeoProbe = true, NeoVersion = "26.22.1",
            HasDriverProbe = true,
            Drivers = new[] { new DoctorDriverInfo { Desc = "Intel Arc Pro B70", MatchingDeviceId = @"PCI\VEN_8086&DEV_E223", Version = "32.0.101.6881" } },
            HasZeLoaderProbe = true,
            ZeLoaderSystem32 = new DoctorDllInfo { Path = @"C:\Windows\System32\ze_loader.dll", Exists = true, Version = "1.2.3.0", Exports = DoctorProbeService.RequiredL0Exports },
            ZeLoaderBundled = new DoctorDllInfo { Path = @"C:\engine\ze_loader.dll", Exists = true, Version = "1.1.0.0", Exports = new[] { "zeInit" } },
            Environ = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
                ["SYCL_UR_USE_LEVEL_ZERO_V2"] = "1",
                ["NEO_CACHE_DIR"] = @"C:\neo_cache"
            },
            Gpus = new[] {
                new DoctorGpuSummary { Index = 0, Vendor = "0x8086", Name = "Intel Arc Pro B70", IsB70 = true, GpuProfile = "b70", Chip = "BMG-G31", VramGiB = 32.0 },
                new DoctorGpuSummary { Index = 1, Vendor = "0x8086", Name = "Intel Arc Pro B70", IsB70 = true, GpuProfile = "b70", Chip = "BMG-G31", VramGiB = 32.0 },
                new DoctorGpuSummary { Index = 2, Vendor = "0x8086", Name = "Intel UHD Graphics 770", SharedMemory = true, VramGiB = 0 }
            },
            HasWheaProbe = true, Whea17Count = 5,
            HasAspmProbe = true, AspmAcIndex = 2,
            NeoCacheDirExists = true, NeoCacheDirIsDirectory = true, NeoCacheDirWritable = true, NeoCacheDirFreeGiB = 0.5,
            HasCommitProbe = true, CommitLimitMb = 40000, CommitAvailMb = 30000, PhysTotalMb = 32768,
            HasOpenClPalProbe = true,
            OpenClPalEntries = new[] { new DoctorOpenClPalEntry { Platform = "AMD Accelerated Parallel Processing", Vendor = "0x1002", DriverVersion = "3661.0 (PAL,LC)", Os = "windows", SubgroupSize = 32, ObservedSum = 136 } }
        };
        var badChecks = docSvc.EvaluateLocalChecks(badInputs).ToDictionary(c => c.Id, StringComparer.Ordinal);
        Check(badChecks.Count == 11 &&
            badChecks["neo_runtime_version"].Status == "fail" &&
            badChecks["win11_b70_driver"].Status == "fail" &&
            badChecks["ze_loader_conflict"].Status == "fail" &&
            badChecks["l0_v2_env"].Status == "warn" &&
            badChecks["issue_138123_2xbmg_igpu"].Status == "warn" &&
            badChecks["whea_17_cold_ramp"].Status == "fail" &&
            badChecks["win11_pcie_aspm_ac"].Status == "warn" && badChecks["win11_pcie_aspm_ac"].Summary.Contains("0x2") &&
            badChecks["neo_cache_dir"].Status == "warn" &&
            badChecks["win11_wddm_commit_budget"].Status == "fail" &&
            badChecks["amd_opencl_pal_subgroup_canary"].Status == "warn" &&
            badChecks["amd_opencl_pal_subgroup_canary"].Summary.Contains("136") &&
            badChecks["amd_opencl_pal_subgroup_canary"].Summary.Contains("528") &&
            badChecks["b65_super_disambiguation"].Status == "pass",
            "E2 DoctorProbe: flags NEO < 26.44, stale driver, ze_loader shadow, L0_V2, #138123, WHEA-17, ASPM 0x2, NEO_CACHE_DIR, WDDM commit, and OpenCL 136/528 canary");

        var goodInputs = new DoctorProbeInputs {
            IsWindows = true,
            HasNeoProbe = true, NeoVersion = "26.44.40734.8",
            HasDriverProbe = true,
            Drivers = new[] { new DoctorDriverInfo { Desc = "Intel Arc Pro B70", MatchingDeviceId = @"PCI\VEN_8086&DEV_E223", Version = "32.0.101.9261" } },
            HasZeLoaderProbe = true,
            ZeLoaderSystem32 = new DoctorDllInfo { Path = @"C:\Windows\System32\ze_loader.dll", Exists = true, Version = "1.2.3.0", Exports = DoctorProbeService.RequiredL0Exports },
            Environ = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
                ["SYCL_UR_USE_LEVEL_ZERO_V2"] = "0",
                ["ONEAPI_DEVICE_SELECTOR"] = "level_zero:0;level_zero:1",
                ["NEO_CACHE_DIR"] = @"C:\neo_cache"
            },
            Gpus = badInputs.Gpus,
            HasWheaProbe = true, Whea17Count = 0,
            HasAspmProbe = true, AspmAcIndex = 0,
            NeoCacheDirExists = true, NeoCacheDirIsDirectory = true, NeoCacheDirWritable = true, NeoCacheDirFreeGiB = 20.0,
            HasCommitProbe = true, CommitLimitMb = 131072, CommitAvailMb = 100000, PhysTotalMb = 65536,
            HasOpenClPalProbe = true,
            OpenClPalEntries = new[] { new DoctorOpenClPalEntry { Platform = "AMD Accelerated Parallel Processing", Vendor = "0x1002", DriverVersion = "3670.0 (PAL,LC)", SubgroupSize = 32, ObservedSum = 528 } }
        };
        var goodChecks = docSvc.EvaluateLocalChecks(goodInputs);
        Check(goodChecks.All(c => c.Status == "pass"),
            "E2 DoctorProbe: all 11 checks pass with allowlisted 9261 driver, NEO >= 26.44, ze_loader v1.2.3, L0_V2=0, isolated #138123, ASPM 0x0, canary 528, and b65_super_disambiguation");

        bool driver8629Ok = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = true, HasDriverProbe = true,
            Drivers = new[] { new DoctorDriverInfo { Version = "32.0.101.8629" } }
        }).Single(c => c.Id == "win11_b70_driver").Status == "pass";
        bool driver8976Ok = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = true, HasDriverProbe = true,
            Drivers = new[] { new DoctorDriverInfo { Version = "32.0.101.8976" } }
        }).Single(c => c.Id == "win11_b70_driver").Status == "pass";
        bool driver9500Warn = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = true, HasDriverProbe = true,
            Drivers = new[] { new DoctorDriverInfo { Version = "32.0.101.9500" } }
        }).Single(c => c.Id == "win11_b70_driver").Status == "warn";
        Check(driver8629Ok && driver8976Ok && driver9500Warn,
            "E2 DoctorProbe: Win11 B70 allowlist accepts 8629/8976 and warns on unlisted 9500");

        string docJsonV2 = Json.Write(new {
            schema_version = 2,
            os = "Windows 11",
            glibc = new { version = "n/a", ok = false },
            gpus = new[] { new { index = 0, pci_slot = "0000:03:00.0", vendor = "0x8086", device = "0xe223", name = "Intel Arc Pro B70", is_b70 = true, is_supported_arc = true, vram_gib = 32.0, gpu_profile = "b70", xe_arch = "xe2", chip = "BMG-G31", shared_memory = false, busy = false } },
            b70_count = 1,
            free_b70_cards = new[] { 0 },
            supported_arc_count = 1,
            free_supported_arc_cards = new[] { 0 },
            level_zero = new { ok = true, loader = @"C:\Windows\System32\ze_loader.dll", intel_gpu = "ze_intel_gpu64.dll", neo_version = "26.44.40734.8" },
            ram_gib = new { total = 64.0, available = 48.0 },
            swap_gib = new { total = 32.0, free = 32.0 },
            disk_free_gib = 100.0,
            warnings = new string[0],
            fixes = new string[0],
            checks_v2 = goodChecks.Select(c => new { id = c.Id, status = c.Status, summary = c.Summary, remediation = c.Remediation, details = c.Details }).ToArray()
        });
        var mockDocSvc = new DoctorProbeService((exe, args, timeout, ct) => Task.FromResult(new DoctorProcessResult { ExitCode = 0, StdOut = docJsonV2 }));
        var parsedDoc = await mockDocSvc.RunDoctorProbeAsync("b70");
        var docSummary = parsedDoc.ClassifyKeyFindings();
        Check(parsedDoc.SchemaVersion == 2 && docSummary.PassCount == 11 && !docSummary.HasFailures && !docSummary.HasWarnings,
            "E2 DoctorProbe: RunDoctorProbeAsync parses b70 doctor --json v2 via injected runner");

        bool rejectedV1 = false;
        try { docSvc.ParseDoctorJsonV2("{\"schema_version\":1,\"checks_v2\":[]}"); }
        catch (InvalidDataException) { rejectedV1 = true; }
        var timeoutDocSvc = new DoctorProbeService((exe, args, timeout, ct) => Task.FromResult(new DoctorProcessResult { TimedOut = true }));
        bool timedOut = false;
        try { await timeoutDocSvc.RunDoctorProbeAsync("b70"); }
        catch (TimeoutException) { timedOut = true; }
        Check(rejectedV1 && timedOut,
            "E2 DoctorProbe: rejects schema_version != 2 and surfaces runner timeout");

        // ===================================================================
        // 3. RFC 8032 Ed25519 + Manifest + GGUF/Jinja Security Preflight Gate
        // ===================================================================
        // RFC 8032 Section 7.1 TEST 1 (empty message)
        byte[] tv1Sk = ModelSecurityPreflightService.HexToBytes("9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60");
        byte[] tv1Pk = ModelSecurityPreflightService.HexToBytes("d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a");
        byte[] tv1Msg = Array.Empty<byte>();
        byte[] tv1Sig = ModelSecurityPreflightService.HexToBytes("e5564300c360ac729086e2cc806e828a84877f1eb8e5d974d873e065224901555fb8821590a33bacc61e39701cf9b46bd25bf5f0595bbe24655141438e7a100b");
        // RFC 8032 Section 7.1 TEST 2 (1-byte message 0x72)
        byte[] tv2Sk = ModelSecurityPreflightService.HexToBytes("4ccd089b28ff96da9db6c346ec114e0f5b8a319f35aba624da8cf6ed4fb8a6fb");
        byte[] tv2Pk = ModelSecurityPreflightService.HexToBytes("3d4017c3e843895a92b70aa74d1b7ebc9c982ccf2ec4968cc0cd55f12af4660c");
        byte[] tv2Msg = ModelSecurityPreflightService.HexToBytes("72");
        byte[] tv2Sig = ModelSecurityPreflightService.HexToBytes("92a009a9f0d4cab8720e820b5f642540a2b27b5416503f8fb3762223ebdb69da085ac1e43e15996e458f3613d0f11d8c387b2eaeb4302aeeb00d291612bb0c00");
        // RFC 8032 Section 7.1 TEST 3 (2-byte message 0xaf82)
        byte[] tv3Sk = ModelSecurityPreflightService.HexToBytes("c5aa8df43f9f837bedb7442f31dcb7b166d38535076f094b85ce3a2e0b4458f7");
        byte[] tv3Pk = ModelSecurityPreflightService.HexToBytes("fc51cd8e6218a1a38da47ed00230f0580816ed13ba3303ac5deb911548908025");
        byte[] tv3Msg = ModelSecurityPreflightService.HexToBytes("af82");
        byte[] tv3Sig = ModelSecurityPreflightService.HexToBytes("6291d657deec24024827e69c3abe01a30ce548a284743a445e3680d7db5ac3ac18ff9b538d16f290ae67f760984dc6594a7c15e9716ed28dc027beceea1ec40a");

        Check(Ed25519Verifier.Verify(tv1Msg, tv1Sig, tv1Pk) &&
            Ed25519Verifier.Verify(tv2Msg, tv2Sig, tv2Pk) &&
            Ed25519Verifier.Verify(tv3Msg, tv3Sig, tv3Pk),
            "E2 Ed25519: verifies official RFC 8032 Section 7.1 Test Vectors 1, 2, and 3");

        byte[] s1 = Ed25519TestSigner.Sign(tv1Sk, tv1Msg, out byte[] p1);
        byte[] s2 = Ed25519TestSigner.Sign(tv2Sk, tv2Msg, out byte[] p2);
        byte[] s3 = Ed25519TestSigner.Sign(tv3Sk, tv3Msg, out byte[] p3);
        Check(p1.SequenceEqual(tv1Pk) && s1.SequenceEqual(tv1Sig) &&
            p2.SequenceEqual(tv2Pk) && s2.SequenceEqual(tv2Sig) &&
            p3.SequenceEqual(tv3Pk) && s3.SequenceEqual(tv3Sig),
            "E2 Ed25519: test signer reproduces RFC 8032 Vectors 1-3 byte-for-byte");

        byte[] badSigFlip = (byte[])tv3Sig.Clone(); badSigFlip[0] ^= 0x01;
        byte[] badSigHighS = (byte[])tv3Sig.Clone();
        // Set S = L (non-canonical, MUST fail).
        byte[] groupL = ModelSecurityPreflightService.HexToBytes("edd3f55c1a631258d69cf7a2def9de1400000000000000000000000000000010");
        Array.Copy(groupL, 0, badSigHighS, 32, 32);
        byte[] nonCanonPk = ModelSecurityPreflightService.HexToBytes("edffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff7f"); // y = p
        byte[] negZeroPk = ModelSecurityPreflightService.HexToBytes("0100000000000000000000000000000000000000000000000000000000000080");  // (0,1) with sign=1
        Check(!Ed25519Verifier.Verify(tv3Msg, badSigFlip, tv3Pk) &&
            !Ed25519Verifier.Verify(new byte[] { 0xaf, 0x83 }, tv3Sig, tv3Pk) &&
            !Ed25519Verifier.Verify(tv3Msg, tv3Sig, tv1Pk) &&
            !Ed25519Verifier.Verify(tv3Msg, badSigHighS, tv3Pk) &&
            !Ed25519Verifier.Verify(tv3Msg, tv3Sig, nonCanonPk) &&
            !Ed25519Verifier.Verify(tv3Msg, tv3Sig, negZeroPk),
            "E2 Ed25519: rejects mutated sig, mutated msg, wrong key, S>=L, y>=p, and negative zero");

        IManifestAndModelSecurityGate secGate = new ModelSecurityPreflightService();
        string tmpDir = Path.Combine(Path.GetTempPath(), "arcane-track-e2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try {
            byte[] payloadFile = Encoding.UTF8.GetBytes("synthetic-engine-binary-payload");
            string filePath = Path.Combine(tmpDir, "arcane.exe");
            File.WriteAllBytes(filePath, payloadFile);
            string fileSha;
            using (var sha = SHA256.Create())
                fileSha = ModelSecurityPreflightService.BytesToHex(sha.ComputeHash(payloadFile));

            var unsignedObj = new Dictionary<string, object> {
                ["version"] = "2.13.0",
                ["files"] = new object[] {
                    new Dictionary<string, object> {
                        ["path"] = "arcane.exe",
                        ["sha256"] = fileSha,
                        ["size_bytes"] = (long)payloadFile.Length
                    }
                }
            };
            string canonicalManifest = ModelSecurityPreflightService.CanonicalizeJson(unsignedObj);
            byte[] manSig = Ed25519TestSigner.Sign(tv1Sk, Encoding.UTF8.GetBytes(canonicalManifest), out byte[] manPk);
            unsignedObj["signature_alg"] = "ed25519";
            unsignedObj["signature"] = ModelSecurityPreflightService.BytesToHex(manSig);
            string signedManifestJson = Json.Write(unsignedObj);

            var okMan = secGate.VerifyManifest(new ManifestVerificationRequest {
                ManifestJson = signedManifestJson,
                TrustedPublicKeyBytes = manPk,
                BaseDirectory = tmpDir,
                MinimumVersion = "2.12.0",
                VerifyFilesOnDisk = true
            });
            Check(okMan.Ok && okMan.VerifiedFileCount == 1 && okMan.Version == "2.13.0",
                "E2 SecurityGate: valid Ed25519-signed manifest with SHA-256 passes");

            var rollbackMan = secGate.VerifyManifest(new ManifestVerificationRequest {
                ManifestJson = signedManifestJson,
                TrustedPublicKeyBytes = manPk,
                BaseDirectory = tmpDir,
                MinimumVersion = "3.0.0"
            });
            var tamperedMan = secGate.VerifyManifest(new ManifestVerificationRequest {
                ManifestJson = signedManifestJson.Replace("2.13.0", "2.14.0"),
                TrustedPublicKeyBytes = manPk,
                BaseDirectory = tmpDir
            });
            var travObj = new Dictionary<string, object> {
                ["version"] = "2.13.0",
                ["files"] = new object[] { new Dictionary<string, object> { ["path"] = "../escape.exe", ["sha256"] = fileSha } }
            };
            byte[] travSig = Ed25519TestSigner.Sign(tv1Sk, Encoding.UTF8.GetBytes(ModelSecurityPreflightService.CanonicalizeJson(travObj)), out _);
            travObj["signature"] = ModelSecurityPreflightService.BytesToHex(travSig);
            var travMan = secGate.VerifyManifest(new ManifestVerificationRequest {
                ManifestJson = Json.Write(travObj),
                TrustedPublicKeyBytes = manPk,
                BaseDirectory = tmpDir
            });
            var dupMan = secGate.VerifyManifest(new ManifestVerificationRequest {
                ManifestJson = "{\"version\":\"2.13.0\",\"version\":\"9.9.9\",\"signature\":\"" + ModelSecurityPreflightService.BytesToHex(manSig) + "\"}",
                TrustedPublicKeyBytes = manPk,
                VerifyFilesOnDisk = false
            });
            File.WriteAllBytes(filePath, Encoding.UTF8.GetBytes("tampered-bytes"));
            var badSizeMan = secGate.VerifyManifest(new ManifestVerificationRequest {
                ManifestJson = signedManifestJson,
                TrustedPublicKeyBytes = manPk,
                BaseDirectory = tmpDir
            });
            byte[] sameLenTampered = (byte[])payloadFile.Clone();
            sameLenTampered[0] ^= 0xFF;
            File.WriteAllBytes(filePath, sameLenTampered);
            var badHashMan = secGate.VerifyManifest(new ManifestVerificationRequest {
                ManifestJson = signedManifestJson,
                TrustedPublicKeyBytes = manPk,
                BaseDirectory = tmpDir
            });
            Check(!rollbackMan.Ok && rollbackMan.HasFindingCode("MANIFEST_ROLLBACK_REJECTED") &&
                !tamperedMan.Ok && tamperedMan.HasFindingCode("MANIFEST_SIGNATURE_INVALID") &&
                !travMan.Ok && travMan.HasFindingCode("PATH_TRAVERSAL") &&
                !dupMan.Ok && dupMan.HasFindingCode("DUPLICATE_JSON_KEY") &&
                !badSizeMan.Ok && badSizeMan.HasFindingCode("MANIFEST_FILE_SIZE_MISMATCH") &&
                !badHashMan.Ok && badHashMan.HasFindingCode("MANIFEST_SHA256_MISMATCH"),
                "E2 SecurityGate: rejects rollback, tampered sig, path traversal, duplicate JSON key, size mismatch, and SHA-256 mismatch");

            // GGUF binary + overlay + malformed metadata
            byte[] cleanGguf = BuildSyntheticGguf(
                kvCount: 2,
                writeKvs: ms => {
                    WriteKvString(ms, "general.architecture", "qwen3");
                    WriteKvString(ms, "tokenizer.chat_template", "{% for m in messages %}<|im_start|>{{ m.role }}\n{{ m.content }}<|im_end|>\n{% endfor %}");
                },
                tensors: new[] { Tuple.Create("blk.0.weight", new ulong[] { 32 }, (uint)0, (ulong)0, new byte[128]) });
            Check(secGate.ScanGgufBytes(cleanGguf).Ok,
                "E2 SecurityGate: clean synthetic GGUF with safe ChatML template passes");

            byte[] cleanPadGguf = BuildSyntheticGguf(
                kvCount: 1,
                writeKvs: ms => WriteKvString(ms, "general.architecture", "qwen3"),
                tensors: new[] { Tuple.Create("blk.0.weight", new ulong[] { 32 }, (uint)0, (ulong)0, new byte[128]) },
                trailingBytes: new byte[16]); // < 32 alignment zeros
            Check(secGate.ScanGgufBytes(cleanPadGguf).Ok,
                "E2 SecurityGate: allows clean alignment-only zero trailing padding");

            byte[] zipOverlay = BuildSyntheticGguf(
                kvCount: 1, writeKvs: ms => WriteKvString(ms, "general.architecture", "qwen3"),
                tensors: new[] { Tuple.Create("blk.0.weight", new ulong[] { 32 }, (uint)0, (ulong)0, new byte[128]) },
                trailingBytes: new byte[] { 0x50, 0x4B, 0x03, 0x04, 0, 0 });
            byte[] peOverlay = BuildSyntheticGguf(
                kvCount: 1, writeKvs: ms => WriteKvString(ms, "general.architecture", "qwen3"),
                tensors: new[] { Tuple.Create("blk.0.weight", new ulong[] { 32 }, (uint)0, (ulong)0, new byte[128]) },
                trailingBytes: Encoding.ASCII.GetBytes("MZ\x90\x00extra"));
            byte[] elfOverlay = BuildSyntheticGguf(
                kvCount: 1, writeKvs: ms => WriteKvString(ms, "general.architecture", "qwen3"),
                tensors: new[] { Tuple.Create("blk.0.weight", new ulong[] { 32 }, (uint)0, (ulong)0, new byte[128]) },
                trailingBytes: new byte[] { 0x7F, 0x45, 0x4C, 0x46, 2, 1 });
            byte[] badMagic = BuildSyntheticGguf(magic: "XXXX");
            byte[] kvBomb = BuildSyntheticGguf(kvCountOverride: 999999);
            byte[] badType = BuildSyntheticGguf(
                kvCount: 1, writeKvs: ms => WriteKvString(ms, "general.architecture", "qwen3"),
                tensors: new[] { Tuple.Create("bad.w", new ulong[] { 32 }, (uint)1008, (ulong)0, new byte[128]) });
            Check(secGate.ScanGgufBytes(zipOverlay).HasFindingCode("EOF_OVERLAY_ZIP") &&
                secGate.ScanGgufBytes(peOverlay).HasFindingCode("EOF_OVERLAY_PE") &&
                secGate.ScanGgufBytes(elfOverlay).HasFindingCode("EOF_OVERLAY_ELF") &&
                secGate.ScanGgufBytes(badMagic).HasFindingCode("BAD_MAGIC") &&
                secGate.ScanGgufBytes(kvBomb).HasFindingCode("KV_COUNT_BOMB") &&
                secGate.ScanGgufBytes(badType).HasFindingCode("INVALID_GGML_TYPE"),
                "E2 SecurityGate: detects ZIP/PE/ELF EOF overlays, bad magic, kv_count bomb, and runtime-only GGML type 1008");

            // Jinja SSTI patterns
            string[] sstiPayloads = {
                "{{ ''.__class__.__mro__[1].__subclasses__() }}",
                "{{ x.__globals__.__builtins__ }}",
                "{{ cycler.__init__.__globals__.os.popen('id').read() }}",
                "{{ joiner() }}",
                "{{ namespace.__init__ }}",
                "{{ lipsum() }}",
                "{{ os.system('whoami') }}",
                "{{ ''['__cla' ~ 'ss__'] }}",
                "{{ x|attr('__globals__') }}",
                "{% include 'secret.txt' %}",
                "{% for i in range(999999) %}{% endfor %}",
                "{% macro a() %}{{ a() }}{% endmacro %}"
            };
            bool allSstiBlocked = sstiPayloads.All(p => secGate.AnalyzeJinjaTemplate(p).Any(f => f.Severity == "ERROR"));
            Check(allSstiBlocked, "E2 SecurityGate: Jinja AST scanner blocks all 12 SSTI/DoS/obfuscation payloads");

            string[] extraBlockedPayloads = {
                "{{ x['__globals__'] }}",
                "{{ x['func_globals'] }}",
                "{% macro bomb() %}{{ bomb() }}{% endmacro %}",
                "{% macro format_argument() %}{{ format_argument() }}{% endmacro %}",
                "{% macro format_argument(arg) %}{{ format_argument(arg) }}{% endmacro %}",
                "{% macro evil(x) %}{% if x %}{{ evil(x) }}{% endif %}{% endmacro %}"
            };
            Check(extraBlockedPayloads.All(p => secGate.AnalyzeJinjaTemplate(p).Any(f => f.Severity == "ERROR")),
                "E2 SecurityGate: still blocks dunder/runtime subscript, bomb(), unguarded format_argument, and non-allowlisted recursion");

            // Track H3: Astra Jinja comment lexing + overlapping delimiter + early-close injection + NFKC fullwidth SSTI evasions
            string[] h3SafeComments = {
                "{%- else -%} {#- Do not reorder media independently of the processor's already-collected inputs -#}",
                "{#-#}",
                "{##}",
                "{#--#}",
                "{#---#}",
                "{# plain 'comment' #}",
                "{#- left 'trimmed' #}",
                "{# right 'trimmed' -#}",
                "{#- both 'trimmed' -#}",
                "{# - #}",
                "{# -#}",
                "{# a --#}",
                "{#+#}",
                "{#+ foo +#}",
                "{#- Security note: don't allow __class__, cycler.__init__.__globals__, {% import 'os' %}, or {% raw %} -#}{{ message['content'] }}",
                "{% raw %}{{ ''.__class__ }} {# ' {% set x = \" {% endraw %}",
                "{{{'a': {'b': 1}}}}",
                "{{ \"{#- unclosed comment start\" }}"
            };
            Check(h3SafeComments.All(t => secGate.AnalyzeJinjaTemplate(t).Length == 0),
                "H3 SecurityGate: passes Agent-Venus {#- processor's -#}, {#-#} overlapping delimiters, raw blocks, and nested dicts with 0 findings");

            string[] h3BlockedPayloads = {
                "{# \"fake string #} {{ cycler.__init__.__globals__ }} \" #}",
                "{# 'fake string #} {{ ''.__class__.__mro__[1].__subclasses__() }} ' #}",
                "{#- \"unclosed #}{{ lipsum() }}\" -#}",
                "{#- 'escaped? \\'#}{{ 'x'|attr('__init__') }} -#}",
                "{# ends here \\#}{{ cycler }}",
                "{# outer {# inner #}{{ ''.__class__ }}",
                "{# {% raw %} #}{{ cycler }}",
                "{% set r = \"{% raw %}\" %}{{ lipsum }}",
                "{% raw %}{% endraw foo %}",
                "{% raw %}{{ safe }} never closed",
                "{#",
                "{#-",
                "{#-#",
                "{#}",
                "{#- comment closed with wrong delim -%}",
                "{{ obj.\uFF3F\uFF3Fclass\uFF3F\uFF3F }}",
                "{{ obj[\"\uFF3F\uFF3Fclass\uFF3F\uFF3F\"] }}",
                "{{ obj[\"\\uFF3F\\uFF3Fclass\\uFF3F\\uFF3F\"] }}",
                "{{ obj[\"\uFF3F\uFF3Fglobals\uFF3F\uFF3F\"] }}",
                "{{ \uFF3F\uFF3Fimport\uFF3F\uFF3F('os') }}",
                "{{ \uFF43\uFF59\uFF43\uFF4C\uFF45\uFF52 }}",
                "{{ x|\uFF41\uFF54\uFF54\uFF52('\uFF3F\uFF3Fglobals\uFF3F\uFF3F') }}",
                "{{ obj.\uFF46\uFF55\uFF4E\uFF43\uFF3F\uFF47\uFF4C\uFF4F\uFF42\uFF41\uFF4C\uFF53 }}",
                "{{ obj._TemplateReference__context }}",
                "{{ obj[\"\\x5f\\x5fclass\\x5f\\x5f\"] }}",
                "{{ obj[\"\\137\\137class\\137\\137\"] }}",
                "{{ items | map('attr', '__class__') }}",
                "{{ items | map('\uFF41\uFF54\uFF54\uFF52', 'role') }}",
                "{{ obj.gi_frame.tb_next }}",
                "{{ cycler.__init__.__globals__"
            };
            Check(h3BlockedPayloads.All(p => secGate.AnalyzeJinjaTemplate(p).Any(f => f.Severity == "ERROR")),
                "H3 SecurityGate: blocks early-close comment injections, unclosed {#-#}, raw escapes, and NFKC fullwidth/escaped SSTI evasions");

            // Gemma-4-style chat_template regression (literal dict subscripting + bounded schema-formatting macros)
            string gemma4Template =
                "{%- macro format_argument(argument, escape_keys=True) -%}" +
                "{%- if argument['type'] | upper == 'OBJECT' -%}" +
                "{{- '{' -}}{{- format_parameters(argument['properties'], argument['required']) -}}{{- '}' -}}" +
                "{%- elif argument['type'] | upper == 'ARRAY' -%}" +
                "{{- '[' -}}{%- if argument['items'] -%}{{- format_argument(argument['items'], escape_keys=False) -}}{%- endif -%}{{- ']' -}}" +
                "{%- else -%}" +
                "{{- argument['type'] | upper -}}" +
                "{%- if argument['description'] -%}: {{ argument['description'] }}{%- endif -%}" +
                "{%- endif -%}" +
                "{%- endmacro -%}" +
                "{%- macro format_parameters(properties, required) -%}" +
                "{%- for key, prop in properties | dictsort -%}" +
                "{{ key }}:{{ prop['type'] }}:{{ prop['description'] }}:{{ prop['object'] }}:{{ prop['input'] }}:{{ format_argument(prop) }}" +
                "{%- endfor -%}" +
                "{%- endmacro -%}" +
                "{%- for tool in tools -%}{{ format_parameters(tool['function']['parameters']['properties'], tool['function']['parameters']['required']) }}{%- endfor -%}" +
                "{%- for m in messages -%}<|turn>{{ m['role'] }}\n{{ m['content'] }}<turn|>\n{%- endfor -%}";
            var gemma4Findings = secGate.AnalyzeJinjaTemplate(gemma4Template);
            byte[] gemma4Gguf = BuildSyntheticGguf(
                kvCount: 2,
                writeKvs: ms => {
                    WriteKvString(ms, "general.architecture", "gemma4");
                    WriteKvString(ms, "tokenizer.chat_template", gemma4Template);
                });
            var gemma4Report = secGate.ScanGgufBytes(gemma4Gguf, strict: true);
            Check(gemma4Findings.Length == 0 && gemma4Report.Ok && gemma4Report.ErrorCount == 0 && gemma4Report.WarnCount == 0,
                "E2 SecurityGate: allows Gemma-4-style prop['type'] and bounded format_parameters/format_argument macros with 0 errors");

            // BPE merges ("../ ../", "/../") + multilingual RTL/bidi tokens in tokenizer.ggml.tokens / merges
            byte[] bpeVocabGguf = BuildSyntheticGguf(
                kvCount: 3,
                writeKvs: ms => {
                    WriteKvString(ms, "general.architecture", "qwen3");
                    WriteKvStringArray(ms, "tokenizer.ggml.tokens", new[] {
                        "<bos>", "../", "/../", "hello\u202Eworld", "marhaba\u061C", "isol\u2066ate\u2069"
                    });
                    WriteKvStringArray(ms, "tokenizer.ggml.merges", new[] {
                        ".. /", "../ ../", "/../ ..", "a\u061C b\u202E"
                    });
                });
            var bpeReport = secGate.ScanGgufBytes(bpeVocabGguf, strict: true);
            byte[] nonVocabBidiGguf = BuildSyntheticGguf(
                kvCount: 1, writeKvs: ms => WriteKvString(ms, "general.description", "bad \u202Edesc"));
            byte[] nonVocabTravGguf = BuildSyntheticGguf(
                kvCount: 1, writeKvs: ms => WriteKvString(ms, "split.path", "../escape.gguf"));
            Check(bpeReport.Ok && bpeReport.ErrorCount == 0 && bpeReport.WarnCount == 0 &&
                !secGate.ScanGgufBytes(nonVocabBidiGguf).Ok && secGate.ScanGgufBytes(nonVocabBidiGguf).HasFindingCode("UNICODE_BIDI_OVERRIDE") &&
                !secGate.ScanGgufBytes(nonVocabTravGguf).Ok && secGate.ScanGgufBytes(nonVocabTravGguf).HasFindingCode("PATH_TRAVERSAL"),
                "E2 SecurityGate: allows BPE ../ ../ merges and multilingual RTL/bidi vocab tokens while blocking bidi/traversal in non-vocab metadata");

            // Unicode bidi overrides & marks
            var bidiErrFindings = secGate.AnalyzeJinjaTemplate("hello \u202Eworld\u2066\u061C");
            var bidiWarnFindings = secGate.AnalyzeJinjaTemplate("hello \u200Eworld");
            byte[] bidiGguf = BuildSyntheticGguf(
                kvCount: 1, writeKvs: ms => WriteKvString(ms, "tokenizer.chat_template", "hi \u200Fthere"));
            Check(bidiErrFindings.Any(f => f.Code == "UNICODE_BIDI_OVERRIDE" && f.Severity == "ERROR") &&
                bidiWarnFindings.Any(f => f.Code == "UNICODE_BIDI_MARK" && f.Severity == "WARN") &&
                secGate.ScanGgufBytes(bidiGguf, strict: false).Ok &&
                !secGate.ScanGgufBytes(bidiGguf, strict: true).Ok,
                "E2 SecurityGate: blocks bidi overrides U+202E/U+2066/U+061C and treats U+200E/U+200F as WARN (ERROR in strict)");

            // Special token 248068 collision checks
            byte[] tok248Bad = BuildSyntheticGguf(
                kvCount: 2,
                writeKvs: ms => {
                    WriteKvString(ms, "general.architecture", "qwen35");
                    WriteKvU32(ms, "tokenizer.ggml.bos_token_id", 248068);
                });
            byte[] added248Bad = BuildSyntheticGguf(
                kvCount: 2,
                writeKvs: ms => {
                    WriteKvString(ms, "general.architecture", "qwen35");
                    WriteKvStringArray(ms, "tokenizer.ggml.added_tokens", new[] { "{\"id\":248068,\"content\":\"<|im_end|>\"}" });
                });
            Check(secGate.ScanGgufBytes(tok248Bad).HasFindingCode("TOKEN_248068_COLLISION") &&
                secGate.ScanGgufBytes(added248Bad).HasFindingCode("TOKEN_248068_COLLISION"),
                "E2 SecurityGate: blocks reserved special token 248068 collision in bos_token_id and added_tokens");

            // ===================================================================
            // 4. ICatalogV2Validator / CatalogV2Validator
            // ===================================================================
            ICatalogV2Validator catValidator = new CatalogV2Validator();
            string validSha = new string('a', 64);
            string validCatJson = Json.Write(new {
                schema_version = 2,
                models = new[] {
                    new {
                        id = "qwen3.5-9b-q4km",
                        name = "Qwen3.5 9B Q4_K_M",
                        architecture = "qwen35",
                        url = "https://huggingface.co/unsloth/Qwen3.5-9B-GGUF/resolve/main/Qwen3.5-9B-Q4_K_M.gguf",
                        sha256 = validSha,
                        quantization = "Q4_K_M",
                        vram_mb = 6144,
                        context_length = 32768,
                        size_bytes = 5600000000L,
                        draft_model = "drafters/mtp-qwen35-q4.gguf",
                        vision_mmproj = "https://huggingface.co/unsloth/Qwen3.5-9B-GGUF/resolve/main/mmproj-BF16.gguf",
                        preserve_thinking = true,
                        lora_compatible = true,
                        aliases = new[] { "qwen3.5-9b", "ajax-9b" },
                        files = new[] {
                            new { path = "Qwen3.5-9B-Q4_K_M.gguf", url = "https://huggingface.co/unsloth/Qwen3.5-9B-GGUF/resolve/main/Qwen3.5-9B-Q4_K_M.gguf", sha256 = validSha, size_bytes = 5600000000L, role = "main" }
                        }
                    }
                }
            });
            var okCat = catValidator.Validate(validCatJson);
            Check(okCat.Valid && okCat.SchemaVersion == 2 && okCat.ModelCount == 1 &&
                okCat.Models[0].PreserveThinking == true && okCat.Models[0].LoraCompatible == true &&
                okCat.Models[0].DraftModel == "drafters/mtp-qwen35-q4.gguf",
                "E2 CatalogV2: accepts valid schema_version=2 catalog with optional draft_model/vision_mmproj/preserve_thinking/lora_compatible");

            var badSchema = catValidator.Validate("{\"schema_version\":1,\"models\":[]}");
            var dupKeyCat = catValidator.Validate("{\"schema_version\":2,\"schema_version\":2,\"models\":[]}");
            var badEntries = catValidator.Validate(Json.Write(new {
                schema_version = 2,
                models = new object[] {
                    new {
                        id = "dup-model", name = "Bad 1",
                        url = "http://insecure.example/m.gguf", sha256 = "not-hex",
                        quantization = "Q4_K_M", vram_mb = -10, context_length = 64,
                        draft_model = "../escape.gguf", vision_mmproj = "file:///etc/passwd",
                        preserve_thinking = "yes", lora_compatible = 1
                    },
                    new {
                        id = "DUP-MODEL", name = "Bad 2",
                        url = "https://huggingface.co/a/b/../../evil.gguf", sha256 = validSha,
                        quantization = "Q4_K_M", vram_mb = 4096, context_length = 8192
                    }
                }
            }));
            Check(!badSchema.Valid && badSchema.HasIssueCode("SCHEMA_VERSION_INVALID") &&
                !dupKeyCat.Valid && dupKeyCat.HasIssueCode("DUPLICATE_JSON_KEY") &&
                !badEntries.Valid &&
                badEntries.HasIssueCode("MODEL_URL_INVALID") &&
                badEntries.HasIssueCode("MODEL_SHA256_INVALID") &&
                badEntries.HasIssueCode("MODEL_VRAM_OUT_OF_RANGE") &&
                badEntries.HasIssueCode("MODEL_CONTEXT_OUT_OF_RANGE") &&
                badEntries.HasIssueCode("PATH_TRAVERSAL") &&
                badEntries.HasIssueCode("MODEL_BOOL_FIELD_INVALID") &&
                badEntries.HasIssueCode("DUPLICATE_MODEL_ID"),
                "E2 CatalogV2: rejects wrong schema, duplicate JSON key, duplicate ID, non-HTTPS URL, bad SHA-256, traversal, out-of-range bounds, and non-bool flags");
        } finally {
            try { Directory.Delete(tmpDir, true); } catch { }
        }
    }
}
