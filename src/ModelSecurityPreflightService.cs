using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    internal interface IManifestAndModelSecurityGate
    {
        ManifestVerificationResult VerifyManifest(ManifestVerificationRequest request);
        PreflightReport ScanGgufFile(string path, bool strict = false, PreflightLimits limits = null);
        PreflightReport ScanGgufBytes(byte[] data, bool strict = false, PreflightLimits limits = null, string name = "<memory>");
        SecurityFinding[] AnalyzeJinjaTemplate(string template, string key = "tokenizer.chat_template", PreflightLimits limits = null);
    }

    internal sealed class SecurityFinding
    {
        internal string Severity { get; set; } // "ERROR" | "WARN"
        internal string Code { get; set; }
        internal string Message { get; set; }
        internal Dictionary<string, object> Detail { get; set; } = new Dictionary<string, object>(StringComparer.Ordinal);
    }

    internal sealed class PreflightLimits
    {
        internal long MaxTensorCount { get; set; } = 1000000;
        internal long MaxKvCount { get; set; } = 1000000;
        internal long MaxStringBytes { get; set; } = 64L * 1024 * 1024;
        internal int MaxKeyBytes { get; set; } = 4096;
        internal int MaxTensorNameBytes { get; set; } = 4096;
        internal long MaxArrayCount { get; set; } = 10000000;
        internal int MaxArrayDepth { get; set; } = 8;
        internal int MaxDims { get; set; } = 4;
        internal long MaxTensorElements { get; set; } = 1L << 50;
        internal int MaxAlignment { get; set; } = 1 << 20;
        internal int MaxTemplateBytes { get; set; } = 256 * 1024;
        internal int MaxTemplateTokens { get; set; } = 50000;
        internal int MaxRangeIters { get; set; } = 10000;
        internal int MaxRepeatChars { get; set; } = 16384;
        internal int MaxLoopDepth { get; set; } = 8;
        internal int MaxTokenStrBytes { get; set; } = 2048;
        internal int MaxOverlayProbeBytes { get; set; } = 65536;
        internal int MaxStoredVocabTokens { get; set; } = 500000;
    }

    internal sealed class PreflightReport
    {
        internal string Schema { get; set; } = "b70.gguf_security_preflight.v1";
        internal string Path { get; set; } = "";
        internal bool Ok { get; set; }
        internal bool Strict { get; set; }
        internal int? Version { get; set; }
        internal long? KvCount { get; set; }
        internal long? TensorCount { get; set; }
        internal int Alignment { get; set; } = 32;
        internal long? DataOffset { get; set; }
        internal long? ExpectedDataEnd { get; set; }
        internal long FileSize { get; set; }
        internal SecurityFinding[] Findings { get; set; } = Array.Empty<SecurityFinding>();

        internal int ErrorCount => Findings == null ? 0 : Findings.Count(f => f.Severity == "ERROR");
        internal int WarnCount => Findings == null ? 0 : Findings.Count(f => f.Severity == "WARN");
        internal bool HasFindingCode(string code) =>
            Findings != null && Findings.Any(f => string.Equals(f.Code, code, StringComparison.OrdinalIgnoreCase));
    }

    internal sealed class ManifestVerificationRequest
    {
        internal string ManifestJson { get; set; }
        internal byte[] TrustedPublicKeyBytes { get; set; }
        internal byte[] DetachedSignatureBytes { get; set; }
        internal byte[] CanonicalPayloadOverride { get; set; }
        internal string BaseDirectory { get; set; }
        internal string MinimumVersion { get; set; }
        internal bool VerifyFilesOnDisk { get; set; } = true;
        internal bool AllowEqualVersion { get; set; } = true;
    }

    internal sealed class ManifestVerificationResult
    {
        internal bool Ok { get; set; }
        internal string Version { get; set; }
        internal int VerifiedFileCount { get; set; }
        internal string CanonicalPayloadUtf8 { get; set; }
        internal SecurityFinding[] Findings { get; set; } = Array.Empty<SecurityFinding>();
        internal bool HasFindingCode(string code) =>
            Findings != null && Findings.Any(f => string.Equals(f.Code, code, StringComparison.OrdinalIgnoreCase));
    }

    // Pure-C# RFC 8032 Ed25519 signature verifier using TweetNaCl-style 16-limb GF(2^255-19) arithmetic
    // and System.Security.Cryptography.SHA512. Zero external NuGet or System.Numerics dependencies.
    internal static class Ed25519Verifier
    {
        static readonly long[] Gf0 = new long[16];
        static readonly long[] Gf1 = { 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
        static readonly long[] D = {
            0x78a3, 0x1359, 0x4dca, 0x75eb, 0xd8ab, 0x4141, 0x0a4d, 0x0070,
            0xe898, 0x7779, 0x4079, 0x8cc7, 0xfe73, 0x2b6f, 0x6cee, 0x5203
        };
        static readonly long[] D2 = {
            0xf159, 0x26b2, 0x9b94, 0xebd6, 0xb156, 0x8283, 0x149a, 0x00e0,
            0xd130, 0xeef3, 0x80f2, 0x198e, 0xfce7, 0x56df, 0xd9dc, 0x2406
        };
        static readonly long[] BaseX = {
            0xd51a, 0x8f25, 0x2d60, 0xc956, 0xa7b2, 0x9525, 0xc760, 0x692c,
            0xdc5c, 0xfdd6, 0xe231, 0xc0a4, 0x53fe, 0xcd6e, 0x36d3, 0x2169
        };
        static readonly long[] BaseY = {
            0x6658, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666,
            0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666
        };
        static readonly long[] SqrtM1 = {
            0xa0b0, 0x4a0e, 0x1b27, 0xc4ee, 0xe478, 0xad2f, 0x1806, 0x2f43,
            0xd7a7, 0x3dfb, 0x0099, 0x2b4d, 0xdf0b, 0x4fc1, 0x2480, 0x2b83
        };
        // Prime p = 2^255 - 19 in little-endian bytes.
        static readonly byte[] FieldP = {
            0xed, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff,
            0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff,
            0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff,
            0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x7f
        };
        // Group order L = 2^252 + 27742317777372353535851937790883648493 in little-endian bytes.
        static readonly byte[] GroupL = {
            0xed, 0xd3, 0xf5, 0x5c, 0x1a, 0x63, 0x12, 0x58,
            0xd6, 0x9c, 0xf7, 0xa2, 0xde, 0xf9, 0xde, 0x14,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x10
        };
        static readonly ulong[] L64 = {
            0xed, 0xd3, 0xf5, 0x5c, 0x1a, 0x63, 0x12, 0x58,
            0xd6, 0x9c, 0xf7, 0xa2, 0xde, 0xf9, 0xde, 0x14,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x10
        };

        static bool LessThan32(byte[] a, int aOff, byte[] modulus, bool maskTopBit)
        {
            for (int i = 31; i >= 0; i--) {
                byte av = a[aOff + i];
                if (maskTopBit && i == 31) av &= 0x7F;
                if (av < modulus[i]) return true;
                if (av > modulus[i]) return false;
            }
            return false;
        }

        static void SetGf(long[] o, long[] a)
        {
            Array.Copy(a, 0, o, 0, 16);
        }

        static void Car25519(long[] o)
        {
            for (int i = 0; i < 16; i++) {
                o[i] += 65536L;
                long c = o[i] >> 16;
                if (i < 15) o[i + 1] += c - 1;
                else o[0] += 38 * (c - 1);
                o[i] -= c << 16;
            }
        }

        static void Sel25519(long[] p, long[] q, long b)
        {
            long c = ~(b - 1);
            for (int i = 0; i < 16; i++) {
                long t = c & (p[i] ^ q[i]);
                p[i] ^= t;
                q[i] ^= t;
            }
        }

        static void AddGf(long[] o, long[] a, long[] b)
        {
            for (int i = 0; i < 16; i++) o[i] = a[i] + b[i];
        }

        static void SubGf(long[] o, long[] a, long[] b)
        {
            for (int i = 0; i < 16; i++) o[i] = a[i] - b[i];
        }

        static void MulGf(long[] o, long[] a, long[] b)
        {
            long[] t = new long[31];
            for (int i = 0; i < 16; i++)
                for (int j = 0; j < 16; j++)
                    t[i + j] += a[i] * b[j];
            for (int i = 0; i < 15; i++)
                t[i] += 38 * t[i + 16];
            for (int i = 0; i < 16; i++) o[i] = t[i];
            Car25519(o);
            Car25519(o);
        }

        static void SqrGf(long[] o, long[] a)
        {
            MulGf(o, a, a);
        }

        static void InvGf(long[] o, long[] i)
        {
            long[] c = new long[16];
            SetGf(c, i);
            for (int a = 253; a >= 0; a--) {
                SqrGf(c, c);
                if (a != 2 && a != 4) MulGf(c, c, i);
            }
            SetGf(o, c);
        }

        static void Pow2523(long[] o, long[] i)
        {
            long[] c = new long[16];
            SetGf(c, i);
            for (int a = 250; a >= 0; a--) {
                SqrGf(c, c);
                if (a != 1) MulGf(c, c, i);
            }
            SetGf(o, c);
        }

        static void Pack25519(byte[] o, long[] n)
        {
            long[] m = new long[16];
            long[] t = new long[16];
            SetGf(t, n);
            Car25519(t);
            Car25519(t);
            Car25519(t);
            for (int j = 0; j < 2; j++) {
                m[0] = t[0] - 0xffed;
                for (int i = 1; i < 15; i++) {
                    m[i] = t[i] - 0xffff - ((m[i - 1] >> 16) & 1);
                    m[i - 1] &= 0xffff;
                }
                m[15] = t[15] - 0x7fff - ((m[14] >> 16) & 1);
                long b = (m[15] >> 16) & 1;
                m[14] &= 0xffff;
                Sel25519(t, m, 1 - b);
            }
            for (int i = 0; i < 16; i++) {
                o[2 * i] = (byte)(t[i] & 0xff);
                o[2 * i + 1] = (byte)(t[i] >> 8);
            }
        }

        static void Unpack25519(long[] o, byte[] n, int offset)
        {
            for (int i = 0; i < 16; i++)
                o[i] = n[offset + 2 * i] + ((long)n[offset + 2 * i + 1] << 8);
            o[15] &= 0x7fff;
        }

        static int Neq25519(long[] a, long[] b)
        {
            byte[] c = new byte[32];
            byte[] d = new byte[32];
            Pack25519(c, a);
            Pack25519(d, b);
            int diff = 0;
            for (int i = 0; i < 32; i++) diff |= c[i] ^ d[i];
            return diff != 0 ? 1 : 0;
        }

        static int Par25519(long[] a)
        {
            byte[] d = new byte[32];
            Pack25519(d, a);
            return d[0] & 1;
        }

        static bool IsZeroGf(long[] a)
        {
            byte[] d = new byte[32];
            Pack25519(d, a);
            for (int i = 0; i < 32; i++)
                if (d[i] != 0) return false;
            return true;
        }

        static void Cswap(long[][] p, long[][] q, long b)
        {
            for (int i = 0; i < 4; i++) Sel25519(p[i], q[i], b);
        }

        static long[][] NewPoint()
        {
            return new[] { new long[16], new long[16], new long[16], new long[16] };
        }

        static void PointAdd(long[][] p, long[][] q)
        {
            long[] a = new long[16], b = new long[16], c = new long[16], d = new long[16];
            long[] t = new long[16], e = new long[16], f = new long[16], g = new long[16], h = new long[16];
            SubGf(a, p[1], p[0]);
            SubGf(t, q[1], q[0]);
            MulGf(a, a, t);
            AddGf(b, p[0], p[1]);
            AddGf(t, q[0], q[1]);
            MulGf(b, b, t);
            MulGf(c, p[3], q[3]);
            MulGf(c, c, D2);
            MulGf(d, p[2], q[2]);
            AddGf(d, d, d);
            SubGf(e, b, a);
            SubGf(f, d, c);
            AddGf(g, d, c);
            AddGf(h, b, a);
            MulGf(p[0], e, f);
            MulGf(p[1], h, g);
            MulGf(p[2], g, f);
            MulGf(p[3], e, h);
        }

        static void ScalarMult(long[][] p, long[][] q, byte[] s)
        {
            SetGf(p[0], Gf0);
            SetGf(p[1], Gf1);
            SetGf(p[2], Gf1);
            SetGf(p[3], Gf0);
            for (int i = 255; i >= 0; i--) {
                long b = (s[i / 8] >> (i & 7)) & 1;
                Cswap(p, q, b);
                PointAdd(q, p);
                PointAdd(p, p);
                Cswap(p, q, b);
            }
        }

        static void ScalarBase(long[][] p, byte[] s)
        {
            long[][] q = NewPoint();
            SetGf(q[0], BaseX);
            SetGf(q[1], BaseY);
            SetGf(q[2], Gf1);
            MulGf(q[3], BaseX, BaseY);
            ScalarMult(p, q, s);
        }

        static void PackPoint(byte[] r, long[][] p)
        {
            long[] tx = new long[16], ty = new long[16], zi = new long[16];
            InvGf(zi, p[2]);
            MulGf(tx, p[0], zi);
            MulGf(ty, p[1], zi);
            Pack25519(r, ty);
            r[31] ^= (byte)(Par25519(tx) << 7);
        }

        static bool UnpackPointNeg(long[][] r, byte[] p, int offset)
        {
            // Strict RFC 8032 canonical field element check: y < p = 2^255 - 19.
            if (!LessThan32(p, offset, FieldP, maskTopBit: true))
                return false;

            long[] t = new long[16], chk = new long[16], num = new long[16];
            long[] den = new long[16], den2 = new long[16], den4 = new long[16], den6 = new long[16];
            SetGf(r[2], Gf1);
            Unpack25519(r[1], p, offset);
            SqrGf(num, r[1]);
            MulGf(den, num, D);
            SubGf(num, num, r[2]);
            AddGf(den, r[2], den);

            SqrGf(den2, den);
            SqrGf(den4, den2);
            MulGf(den6, den4, den2);
            MulGf(t, den6, num);
            MulGf(t, t, den);
            Pow2523(t, t);
            MulGf(t, t, num);
            MulGf(t, t, den);
            MulGf(t, t, den);
            MulGf(r[0], t, den);

            SqrGf(chk, r[0]);
            MulGf(chk, chk, den);
            if (Neq25519(chk, num) != 0)
                MulGf(r[0], r[0], SqrtM1);

            SqrGf(chk, r[0]);
            MulGf(chk, chk, den);
            if (Neq25519(chk, num) != 0)
                return false;

            int signBit = p[offset + 31] >> 7;
            // RFC 8032 Section 5.1.3: if x == 0 and sign bit is 1, decoding MUST fail.
            if (IsZeroGf(r[0]) && signBit == 1)
                return false;

            // Decode +x matching signBit, then negate x to yield -A for [S]B + [k](-A) == R.
            if (Par25519(r[0]) != signBit)
                SubGf(r[0], Gf0, r[0]);
            SubGf(r[0], Gf0, r[0]);
            MulGf(r[3], r[0], r[1]);
            return true;
        }

        static byte[] ModL(byte[] hash64)
        {
            long[] x = new long[64];
            for (int i = 0; i < 64; i++) x[i] = hash64[i];
            for (int i = 63; i >= 32; i--) {
                long carry = 0;
                for (int j = i - 32; j < i - 12; j++) {
                    x[j] += carry - 16 * x[i] * (long)L64[j - (i - 32)];
                    carry = (x[j] + 128) >> 8;
                    x[j] -= carry << 8;
                }
                x[i - 12] += carry;
                x[i] = 0;
            }
            long c = 0;
            for (int j = 0; j < 32; j++) {
                x[j] += c - (x[31] >> 4) * (long)L64[j];
                c = x[j] >> 8;
                x[j] &= 255;
            }
            for (int j = 0; j < 32; j++)
                x[j] -= c * (long)L64[j];
            byte[] outBytes = new byte[32];
            for (int i = 0; i < 32; i++) {
                x[i + 1] += x[i] >> 8;
                outBytes[i] = (byte)(x[i] & 255);
            }
            return outBytes;
        }

        internal static bool Verify(byte[] message, byte[] signature, byte[] publicKey)
        {
            if (message == null || signature == null || publicKey == null) return false;
            if (signature.Length != 64 || publicKey.Length != 32) return false;
            // RFC 8032 Section 5.1.7: reject non-canonical S >= L.
            if (!LessThan32(signature, 32, GroupL, maskTopBit: false)) return false;

            long[][] negA = NewPoint();
            if (!UnpackPointNeg(negA, publicKey, 0)) return false;

            // Validate R encoding is canonical before comparison as well.
            long[][] checkR = NewPoint();
            if (!UnpackPointNeg(checkR, signature, 0)) return false;

            byte[] hInput = new byte[64 + message.Length];
            Array.Copy(signature, 0, hInput, 0, 32);
            Array.Copy(publicKey, 0, hInput, 32, 32);
            Array.Copy(message, 0, hInput, 64, message.Length);

            byte[] hash64;
            using (var sha = SHA512.Create())
                hash64 = sha.ComputeHash(hInput);
            byte[] k = ModL(hash64);

            byte[] s = new byte[32];
            Array.Copy(signature, 32, s, 0, 32);

            long[][] p = NewPoint();
            long[][] q = NewPoint();
            ScalarMult(p, negA, k);
            ScalarBase(q, s);
            PointAdd(p, q);

            byte[] encodedR = new byte[32];
            PackPoint(encodedR, p);

            int diff = 0;
            for (int i = 0; i < 32; i++) diff |= encodedR[i] ^ signature[i];
            return diff == 0;
        }
    }

    // Pure-C# Ed25519 manifest verifier + GGUF binary & Jinja AST security preflight gate.
    // Mirrors b70-optimization-lab/tools/gguf_security_preflight.py.
    internal sealed class ModelSecurityPreflightService : IManifestAndModelSecurityGate
    {
        static readonly byte[] GgufMagic = Encoding.ASCII.GetBytes("GGUF");
        const int ThinkOpenTokenId = 248068;
        const string CanonicalThinkOpen = "<think>";
        const string CanonicalThinkClose = "</think>";

        const uint GgufTypeUint8 = 0, GgufTypeInt8 = 1, GgufTypeUint16 = 2, GgufTypeInt16 = 3;
        const uint GgufTypeUint32 = 4, GgufTypeInt32 = 5, GgufTypeFloat32 = 6, GgufTypeBool = 7;
        const uint GgufTypeString = 8, GgufTypeArray = 9, GgufTypeUint64 = 10, GgufTypeInt64 = 11, GgufTypeFloat64 = 12;

        static readonly Dictionary<uint, int> ScalarSizes = new Dictionary<uint, int> {
            [GgufTypeUint8] = 1, [GgufTypeInt8] = 1, [GgufTypeUint16] = 2, [GgufTypeInt16] = 2,
            [GgufTypeUint32] = 4, [GgufTypeInt32] = 4, [GgufTypeFloat32] = 4, [GgufTypeBool] = 1,
            [GgufTypeUint64] = 8, [GgufTypeInt64] = 8, [GgufTypeFloat64] = 8
        };

        sealed class GgmlTypeSpec
        {
            internal readonly string Name;
            internal readonly int BlockElems;
            internal readonly int BlockBytes;
            internal GgmlTypeSpec(string name, int blockElems, int blockBytes)
            {
                Name = name;
                BlockElems = blockElems;
                BlockBytes = blockBytes;
            }
        }

        // Canonical GGUF tensor types matching gguf_security_preflight.py (no runtime-only IDs >= 1008).
        static readonly Dictionary<uint, GgmlTypeSpec> GgmlTypes = new Dictionary<uint, GgmlTypeSpec> {
            [0] = new GgmlTypeSpec("F32", 1, 4),
            [1] = new GgmlTypeSpec("F16", 1, 2),
            [2] = new GgmlTypeSpec("Q4_0", 32, 18),
            [3] = new GgmlTypeSpec("Q4_1", 32, 20),
            [6] = new GgmlTypeSpec("Q5_0", 32, 22),
            [7] = new GgmlTypeSpec("Q5_1", 32, 24),
            [8] = new GgmlTypeSpec("Q8_0", 32, 34),
            [9] = new GgmlTypeSpec("Q8_1", 32, 36),
            [10] = new GgmlTypeSpec("Q2_K", 256, 84),
            [11] = new GgmlTypeSpec("Q3_K", 256, 110),
            [12] = new GgmlTypeSpec("Q4_K", 256, 144),
            [13] = new GgmlTypeSpec("Q5_K", 256, 176),
            [14] = new GgmlTypeSpec("Q6_K", 256, 210),
            [15] = new GgmlTypeSpec("Q8_K", 256, 292),
            [16] = new GgmlTypeSpec("IQ2_XXS", 256, 66),
            [17] = new GgmlTypeSpec("IQ2_XS", 256, 74),
            [18] = new GgmlTypeSpec("IQ3_XXS", 256, 98),
            [19] = new GgmlTypeSpec("IQ1_S", 256, 50),
            [20] = new GgmlTypeSpec("IQ4_NL", 32, 18),
            [21] = new GgmlTypeSpec("IQ3_S", 256, 110),
            [22] = new GgmlTypeSpec("IQ2_S", 256, 82),
            [23] = new GgmlTypeSpec("IQ4_XS", 256, 136),
            [24] = new GgmlTypeSpec("I8", 1, 1),
            [25] = new GgmlTypeSpec("I16", 1, 2),
            [26] = new GgmlTypeSpec("I32", 1, 4),
            [27] = new GgmlTypeSpec("I64", 1, 8),
            [28] = new GgmlTypeSpec("F64", 1, 8),
            [29] = new GgmlTypeSpec("IQ1_M", 256, 56),
            [30] = new GgmlTypeSpec("BF16", 1, 2),
            [39] = new GgmlTypeSpec("MXFP4", 32, 17),
            [40] = new GgmlTypeSpec("NVFP4", 64, 36),
            [42] = new GgmlTypeSpec("Q2_0", 64, 18),
            [43] = new GgmlTypeSpec("MXFP8", 32, 33),
            [142] = new GgmlTypeSpec("PQ2_0", 128, 34),
            [143] = new GgmlTypeSpec("PTQ1_0", 128, 28)
        };

        static readonly HashSet<string> KnownSpecialTokens = new HashSet<string>(StringComparer.Ordinal) {
            "<think>", "</think>", "<|im_start|>", "<|im_end|>", "<|tool_call|>", "</tool_call>",
            "<|tool_response|>", "</tool_response>", "<|endoftext|>", "<|end_of_text|>", "<|begin_of_text|>",
            "<|start_header_id|>", "<|end_header_id|>", "<|eot_id|>", "<|system|>", "<|user|>", "<|assistant|>",
            "<start_of_turn>", "<end_of_turn>", "<bos>", "<eos>", "<s>", "</s>"
        };

        static readonly HashSet<char> BidiErrorChars = new HashSet<char> {
            '\u202A', '\u202B', '\u202C', '\u202D', '\u202E',
            '\u2066', '\u2067', '\u2068', '\u2069', '\u061C'
        };
        static readonly HashSet<char> BidiWarnChars = new HashSet<char> { '\u200E', '\u200F' };

        static readonly Regex DangerousCtrlRegex = new Regex(@"[\x01-\x08\x0b\x0c\x0e-\x1f\x7f]", RegexOptions.Compiled);
        static readonly Regex WindowsAbsRegex = new Regex(@"^[A-Za-z]:[\\/]", RegexOptions.Compiled);
        static readonly Regex UncPathRegex = new Regex(@"^\\\\[^\\]+\\", RegexOptions.Compiled);
        static readonly Regex UrlSchemeRegex = new Regex(@"^(?:file|http|https|ftp|smb)://", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex PathKeyRegex = new Regex(
            @"(?:^|\.)(?:split\.(?:file|path|filename|no|prefix)|path|file|filename|filepath|shard|source_path|uri)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex Hex64Regex = new Regex(@"^[0-9a-fA-F]{64}$", RegexOptions.Compiled);
        static readonly Regex Hex128Regex = new Regex(@"^[0-9a-fA-F]{128}$", RegexOptions.Compiled);
        static readonly Regex DunderRegex = new Regex(@"^__[A-Za-z0-9_]+__$", RegexOptions.Compiled);
        static readonly Regex FormatTraversalRegex = new Regex(@"\{[^{}]*(?:\.|\[|__)[^{}]*\}", RegexOptions.Compiled);
        static readonly Regex SystemInjectionRegex = new Regex(
            @"(?:<\|im_start\|>\s*system|<\|system\|>|<\|im_end\|>|<think>|</think>|<\|tool_call\|>|<\|endoftext\|>)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex ScriptMarkersRegex = new Regex(
            @"(?:#!/|import\s+(?:os|sys|subprocess|socket|base64|pickle)|\b(?:eval|exec|__import__)\s*\(|powershell(?:\.exe)?\s|cmd\.exe\s+/c|bash\s+-c|<script[\s>]|curl\s+https?://|wget\s+https?://)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static readonly HashSet<string> ForbiddenDunders = new HashSet<string>(StringComparer.Ordinal) {
            "__class__", "__mro__", "__subclasses__", "__globals__", "__builtins__",
            "__import__", "__init__", "__new__", "__call__", "__reduce__", "__reduce_ex__",
            "__getattribute__", "__getattr__", "__setattr__", "__delattr__", "__dict__",
            "__code__", "__closure__", "__func__", "__self__", "__bases__", "__base__",
            "__loader__", "__spec__", "__module__", "__init_subclass__", "__set_name__",
            "__prepare__", "__wrapped__", "__traceback__", "__frame__"
        };

        static readonly HashSet<string> ForbiddenGlobals = new HashSet<string>(StringComparer.Ordinal) {
            "cycler", "joiner", "lipsum", "config", "request", "session", "g",
            "url_for", "get_flashed_messages", "self",
            "os", "sys", "subprocess", "shutil", "socket", "urllib", "http",
            "pathlib", "io", "open", "eval", "exec", "compile", "execfile",
            "__import__", "getattr", "setattr", "delattr", "hasattr", "globals",
            "locals", "vars", "dir", "type", "object", "memoryview", "breakpoint",
            "input", "importlib", "runpy", "builtins", "popen", "system"
        };

        static readonly HashSet<string> CodecModules = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "codecs", "base64", "pickle", "cpickle", "marshal", "ctypes", "cffi",
            "struct", "zlib", "bz2", "lzma", "binascii"
        };

        static readonly HashSet<string> AttrSelectingFilters = new HashSet<string>(StringComparer.Ordinal) {
            "map", "selectattr", "rejectattr", "groupby", "sort", "sum", "unique", "min", "max"
        };

        static readonly HashSet<string> FilterArgFilters = new HashSet<string>(StringComparer.Ordinal) {
            "map", "select", "reject", "apply"
        };

        static readonly HashSet<string> DangerousRuntimeAttrs = new HashSet<string>(StringComparer.Ordinal) {
            "mro",
            "func_globals", "func_code", "func_closure", "func_defaults", "func_dict",
            "gi_frame", "gi_code", "gi_yieldfrom",
            "cr_frame", "cr_code", "cr_await", "cr_origin",
            "ag_frame", "ag_code", "ag_await",
            "f_globals", "f_locals", "f_builtins", "f_back", "f_code",
            "tb_frame", "tb_next",
            "im_func", "im_self", "im_class"
        };

        static readonly Regex RawEndRegex = new Regex(@"\{%([-+]?)\s*endraw\s*(-?)%\}", RegexOptions.Compiled);

        static readonly HashSet<string> AllowedBoundedRecursiveSchemaMacros = new HashSet<string>(StringComparer.Ordinal) {
            "format_parameters", "format_argument"
        };

        static readonly HashSet<string> UnsafeBlockKeywords = new HashSet<string>(StringComparer.Ordinal) {
            "include", "import", "from", "extends"
        };

        static readonly Tuple<byte[], string, string>[] PolyglotMagic = {
            Tuple.Create(new byte[] { 0x50, 0x4B, 0x03, 0x04 }, "EOF_OVERLAY_ZIP", "ZIP/PK archive header in trailing overlay"),
            Tuple.Create(new byte[] { 0x50, 0x4B, 0x05, 0x06 }, "EOF_OVERLAY_ZIP", "ZIP end-of-central-directory in trailing overlay"),
            Tuple.Create(new byte[] { 0x50, 0x4B, 0x01, 0x02 }, "EOF_OVERLAY_ZIP", "ZIP central directory header in trailing overlay"),
            Tuple.Create(new byte[] { 0x7F, 0x45, 0x4C, 0x46 }, "EOF_OVERLAY_ELF", "ELF binary header in trailing overlay"),
            Tuple.Create(new byte[] { 0xFE, 0xED, 0xFA, 0xCE }, "EOF_OVERLAY_MACHO", "Mach-O 32-bit header in trailing overlay"),
            Tuple.Create(new byte[] { 0xFE, 0xED, 0xFA, 0xCF }, "EOF_OVERLAY_MACHO", "Mach-O 64-bit header in trailing overlay"),
            Tuple.Create(new byte[] { 0xCF, 0xFA, 0xED, 0xFE }, "EOF_OVERLAY_MACHO", "Mach-O 64-bit LE header in trailing overlay"),
            Tuple.Create(new byte[] { 0xCE, 0xFA, 0xED, 0xFE }, "EOF_OVERLAY_MACHO", "Mach-O 32-bit LE header in trailing overlay"),
            Tuple.Create(new byte[] { (byte)'#', (byte)'!' }, "EOF_OVERLAY_SCRIPT", "Shebang script payload in trailing overlay")
        };

        // -------------------------------------------------------------------
        // Canonical JSON + Manifest Ed25519 verification
        // -------------------------------------------------------------------

        internal static string CanonicalizeJson(object value, params string[] excludeTopLevelKeys)
        {
            var excluded = (excludeTopLevelKeys != null && excludeTopLevelKeys.Length > 0)
                ? new HashSet<string>(excludeTopLevelKeys, StringComparer.Ordinal)
                : null;
            var sb = new StringBuilder();
            WriteCanonicalJson(sb, value, excluded);
            return sb.ToString();
        }

        static void WriteCanonicalJson(StringBuilder sb, object value, HashSet<string> excludeKeys)
        {
            if (value == null) {
                sb.Append("null");
                return;
            }
            if (value is bool b) {
                sb.Append(b ? "true" : "false");
                return;
            }
            if (value is string s) {
                WriteJsonString(sb, s);
                return;
            }
            if (value is int i) {
                sb.Append(i.ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (value is long l) {
                sb.Append(l.ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (value is double d) {
                if (double.IsNaN(d) || double.IsInfinity(d))
                    throw new InvalidDataException("Non-finite number in canonical JSON.");
                sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            if (value is decimal dec) {
                sb.Append(dec.ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (value is IDictionary<string, object> dict) {
                sb.Append('{');
                bool first = true;
                foreach (string k in dict.Keys.OrderBy(x => x, StringComparer.Ordinal)) {
                    if (excludeKeys != null && excludeKeys.Contains(k)) continue;
                    if (!first) sb.Append(',');
                    first = false;
                    WriteJsonString(sb, k);
                    sb.Append(':');
                    WriteCanonicalJson(sb, dict[k], null);
                }
                sb.Append('}');
                return;
            }
            if (value is object[] arr) {
                sb.Append('[');
                for (int idx = 0; idx < arr.Length; idx++) {
                    if (idx > 0) sb.Append(',');
                    WriteCanonicalJson(sb, arr[idx], null);
                }
                sb.Append(']');
                return;
            }
            throw new InvalidDataException("Unsupported value type in canonical JSON: " + value.GetType().Name);
        }

        static void WriteJsonString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s) {
                switch (c) {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        internal static bool ContainsPathTraversal(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string[] parts = text.Split('/', '\\');
            for (int i = 0; i < parts.Length; i++) {
                if (parts[i] == "..") return true;
            }
            return false;
        }

        internal static bool IsUnsafeRelativePath(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return true;
            if (text.IndexOf('\0') >= 0 || DangerousCtrlRegex.IsMatch(text)) return true;
            if (text.Any(c => BidiErrorChars.Contains(c))) return true;
            if (text.IndexOf(':') >= 0) return true;
            if (ContainsPathTraversal(text)) return true;
            string[] parts = text.Split('/', '\\');
            for (int i = 0; i < parts.Length; i++) {
                if (SwanSpeculativeToolGuard.IsWindowsReservedDeviceName(parts[i]))
                    return true;
            }
            return text.StartsWith("/", StringComparison.Ordinal) ||
                   text.StartsWith("\\", StringComparison.Ordinal) ||
                   WindowsAbsRegex.IsMatch(text) ||
                   UncPathRegex.IsMatch(text) ||
                   UrlSchemeRegex.IsMatch(text);
        }

        static byte[] DecodeSignature(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string s = raw.Trim();
            if (Hex128Regex.IsMatch(s)) return HexToBytes(s);
            try {
                byte[] b = Convert.FromBase64String(s);
                return b.Length == 64 ? b : null;
            } catch (FormatException) {
                return null;
            }
        }

        internal static byte[] HexToBytes(string hex)
        {
            if (string.IsNullOrEmpty(hex) || (hex.Length & 1) != 0) return null;
            byte[] bytes = new byte[hex.Length / 2];
            for (int i = 0; i < bytes.Length; i++) {
                if (!byte.TryParse(hex.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out bytes[i]))
                    return null;
            }
            return bytes;
        }

        internal static string BytesToHex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++)
                sb.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        public ManifestVerificationResult VerifyManifest(ManifestVerificationRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            var findings = new List<SecurityFinding>();
            var result = new ManifestVerificationResult();

            if (string.IsNullOrWhiteSpace(request.ManifestJson)) {
                findings.Add(new SecurityFinding { Severity = "ERROR", Code = "MANIFEST_EMPTY", Message = "Manifest JSON is empty." });
                result.Findings = findings.ToArray();
                return result;
            }
            if (FitCheckerService.HasInvalidBareJsonToken(request.ManifestJson)) {
                findings.Add(new SecurityFinding { Severity = "ERROR", Code = "MANIFEST_INVALID_JSON", Message = "Manifest JSON contains invalid bare token (NaN/Infinity)." });
                result.Findings = findings.ToArray();
                return result;
            }
            if (CatalogV2Validator.TryFindDuplicateJsonKey(request.ManifestJson, out string dupManifestKey)) {
                findings.Add(new SecurityFinding { Severity = "ERROR", Code = "DUPLICATE_JSON_KEY", Message = "Duplicate JSON key detected in manifest at '" + dupManifestKey + "'." });
                result.Findings = findings.ToArray();
                return result;
            }

            IDictionary<string, object> root;
            try {
                root = Json.Map(Json.Read(request.ManifestJson));
            } catch (Exception ex) {
                findings.Add(new SecurityFinding { Severity = "ERROR", Code = "MANIFEST_INVALID_JSON", Message = "Manifest JSON parse failed: " + ex.Message });
                result.Findings = findings.ToArray();
                return result;
            }

            string version = Json.Str(root, "version") ?? Json.Str(root, "release_tag");
            result.Version = version;

            // Rollback protection check
            if (!string.IsNullOrWhiteSpace(request.MinimumVersion)) {
                int[] cur = DoctorProbeService.ParseVersionTuple(version);
                int[] min = DoctorProbeService.ParseVersionTuple(request.MinimumVersion);
                if (cur == null || min == null) {
                    findings.Add(new SecurityFinding {
                        Severity = "ERROR",
                        Code = "MANIFEST_VERSION_INVALID",
                        Message = "Cannot compare manifest version '" + (version ?? "") + "' against minimum '" + request.MinimumVersion + "'."
                    });
                } else {
                    int cmp = CompareVersionTuples(cur, min);
                    if (cmp < 0 || (!request.AllowEqualVersion && cmp == 0)) {
                        findings.Add(new SecurityFinding {
                            Severity = "ERROR",
                            Code = "MANIFEST_ROLLBACK_REJECTED",
                            Message = "Manifest version '" + version + "' violates minimum allowed version '" + request.MinimumVersion + "'."
                        });
                    }
                }
            }

            // Ed25519 signature check
            if (request.TrustedPublicKeyBytes == null || request.TrustedPublicKeyBytes.Length != 32) {
                findings.Add(new SecurityFinding {
                    Severity = "ERROR",
                    Code = "MANIFEST_PUBLIC_KEY_INVALID",
                    Message = "Trusted Ed25519 public key must be exactly 32 bytes."
                });
            }

            string alg = Json.Str(root, "signature_alg") ?? Json.Str(root, "sig_alg") ?? "ed25519";
            if (!string.Equals(alg, "ed25519", StringComparison.OrdinalIgnoreCase)) {
                findings.Add(new SecurityFinding {
                    Severity = "ERROR",
                    Code = "MANIFEST_UNSUPPORTED_ALG",
                    Message = "Unsupported manifest signature algorithm '" + alg + "' (expected ed25519)."
                });
            }

            byte[] sig = request.DetachedSignatureBytes ?? DecodeSignature(Json.Str(root, "signature"));
            if (sig == null || sig.Length != 64) {
                findings.Add(new SecurityFinding {
                    Severity = "ERROR",
                    Code = "MANIFEST_SIGNATURE_MISSING",
                    Message = "Manifest is missing a valid 64-byte Ed25519 signature."
                });
            }

            byte[] payloadBytes;
            if (request.CanonicalPayloadOverride != null) {
                payloadBytes = request.CanonicalPayloadOverride;
                result.CanonicalPayloadUtf8 = Encoding.UTF8.GetString(payloadBytes);
            } else {
                string canonical = CanonicalizeJson(root, "signature", "signature_alg", "sig_alg");
                result.CanonicalPayloadUtf8 = canonical;
                payloadBytes = Encoding.UTF8.GetBytes(canonical);
            }

            if (sig != null && sig.Length == 64 && request.TrustedPublicKeyBytes != null && request.TrustedPublicKeyBytes.Length == 32 &&
                string.Equals(alg, "ed25519", StringComparison.OrdinalIgnoreCase)) {
                if (!Ed25519Verifier.Verify(payloadBytes, sig, request.TrustedPublicKeyBytes)) {
                    findings.Add(new SecurityFinding {
                        Severity = "ERROR",
                        Code = "MANIFEST_SIGNATURE_INVALID",
                        Message = "Ed25519 manifest signature verification failed."
                    });
                }
            }

            // Validate files array: path traversal + SHA-256 verification
            var filesObj = Json.Get(root, "files");
            int verifiedCount = 0;
            if (filesObj is object[] fileList) {
                string fullBase = !string.IsNullOrWhiteSpace(request.BaseDirectory)
                    ? System.IO.Path.GetFullPath(request.BaseDirectory)
                    : null;
                string fullBasePrefix = fullBase != null
                    ? (fullBase.EndsWith(System.IO.Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                        ? fullBase
                        : fullBase + System.IO.Path.DirectorySeparatorChar)
                    : null;

                foreach (object item in fileList) {
                    var fmap = item as IDictionary<string, object>;
                    if (fmap == null) {
                        findings.Add(new SecurityFinding { Severity = "ERROR", Code = "MANIFEST_FILE_ENTRY_INVALID", Message = "Manifest 'files' entry is not an object." });
                        continue;
                    }
                    string relPath = Json.Str(fmap, "path") ?? Json.Str(fmap, "filename");
                    if (IsUnsafeRelativePath(relPath)) {
                        findings.Add(new SecurityFinding {
                            Severity = "ERROR",
                            Code = "PATH_TRAVERSAL",
                            Message = "Unsafe or traversal path in manifest: '" + (relPath ?? "") + "'."
                        });
                        continue;
                    }
                    string expectedSha = (Json.Str(fmap, "sha256") ?? "").Trim();
                    if (!Hex64Regex.IsMatch(expectedSha)) {
                        findings.Add(new SecurityFinding {
                            Severity = "ERROR",
                            Code = "MANIFEST_SHA256_INVALID",
                            Message = "Manifest file '" + relPath + "' has invalid or missing SHA-256 hex digest."
                        });
                        continue;
                    }
                    if (request.VerifyFilesOnDisk && fullBase != null) {
                        string combined = System.IO.Path.GetFullPath(System.IO.Path.Combine(fullBase, relPath.Replace('/', System.IO.Path.DirectorySeparatorChar)));
                        if (!combined.StartsWith(fullBasePrefix, StringComparison.OrdinalIgnoreCase)) {
                            findings.Add(new SecurityFinding {
                                Severity = "ERROR",
                                Code = "PATH_TRAVERSAL",
                                Message = "Manifest file '" + relPath + "' escapes base directory."
                            });
                            continue;
                        }
                        if (!File.Exists(combined)) {
                            findings.Add(new SecurityFinding {
                                Severity = "ERROR",
                                Code = "MANIFEST_FILE_MISSING",
                                Message = "Manifest file missing on disk: '" + relPath + "'."
                            });
                            continue;
                        }
                        try {
                            string cur = combined;
                            string baseTrim = fullBase.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
                            bool hasReparse = false;
                            while (!string.IsNullOrEmpty(cur) &&
                                   !string.Equals(cur.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar), baseTrim, StringComparison.OrdinalIgnoreCase)) {
                                if ((File.GetAttributes(cur) & FileAttributes.ReparsePoint) != 0) {
                                    hasReparse = true;
                                    break;
                                }
                                string parent = System.IO.Path.GetDirectoryName(cur);
                                if (string.IsNullOrEmpty(parent) || string.Equals(parent, cur, StringComparison.OrdinalIgnoreCase)) break;
                                cur = parent;
                            }
                            if (hasReparse) {
                                findings.Add(new SecurityFinding {
                                    Severity = "ERROR",
                                    Code = "PATH_TRAVERSAL",
                                    Message = "Manifest file '" + relPath + "' traverses a reparse point."
                                });
                                continue;
                            }
                        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
                            findings.Add(new SecurityFinding {
                                Severity = "ERROR",
                                Code = "MANIFEST_FILE_UNREADABLE",
                                Message = "Cannot inspect manifest file '" + relPath + "': " + ex.Message
                            });
                            continue;
                        }
                        object rawSize = Json.Get(fmap, "size_bytes") ?? Json.Get(fmap, "bytes");
                        if (rawSize != null) {
                            long expectedSize;
                            bool validSize = false;
                            if (rawSize is int si) { expectedSize = si; validSize = si >= 0; }
                            else if (rawSize is long sl) { expectedSize = sl; validSize = sl >= 0; }
                            else if (rawSize is string ss && long.TryParse(ss, NumberStyles.None, CultureInfo.InvariantCulture, out expectedSize)) { validSize = true; }
                            else { expectedSize = -1; }
                            if (!validSize) {
                                findings.Add(new SecurityFinding {
                                    Severity = "ERROR",
                                    Code = "MANIFEST_FILE_SIZE_INVALID",
                                    Message = "File '" + relPath + "' has invalid size_bytes value."
                                });
                                continue;
                            }
                            long actualSize = new FileInfo(combined).Length;
                            if (actualSize != expectedSize) {
                                findings.Add(new SecurityFinding {
                                    Severity = "ERROR",
                                    Code = "MANIFEST_FILE_SIZE_MISMATCH",
                                    Message = "File '" + relPath + "' size mismatch (expected " + expectedSize + ", got " + actualSize + ")."
                                });
                                continue;
                            }
                        }
                        string actualSha;
                        try {
                            actualSha = WindowsEngineInstaller.ComputeFileSha256(combined);
                        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
                            findings.Add(new SecurityFinding {
                                Severity = "ERROR",
                                Code = "MANIFEST_FILE_UNREADABLE",
                                Message = "Cannot read manifest file '" + relPath + "': " + ex.Message
                            });
                            continue;
                        }
                        if (!string.Equals(actualSha, expectedSha, StringComparison.OrdinalIgnoreCase)) {
                            findings.Add(new SecurityFinding {
                                Severity = "ERROR",
                                Code = "MANIFEST_SHA256_MISMATCH",
                                Message = "File '" + relPath + "' SHA-256 mismatch."
                            });
                            continue;
                        }
                        verifiedCount++;
                    }
                }
            }

            result.VerifiedFileCount = verifiedCount;
            result.Findings = findings.ToArray();
            result.Ok = findings.All(f => f.Severity != "ERROR");
            return result;
        }

        static int CompareVersionTuples(int[] a, int[] b)
        {
            int max = Math.Max(a.Length, b.Length);
            for (int i = 0; i < max; i++) {
                int av = i < a.Length ? a[i] : 0;
                int bv = i < b.Length ? b[i] : 0;
                if (av != bv) return av.CompareTo(bv);
            }
            return 0;
        }

        // -------------------------------------------------------------------
        // Text hygiene & Jinja chat-template tokenizer / AST analyzer
        // -------------------------------------------------------------------

        static void ScanTextHygiene(string text, string context, List<SecurityFinding> findings, bool isTemplate, bool isPathKey)
        {
            if (text.IndexOf('\0') >= 0) {
                findings.Add(new SecurityFinding {
                    Severity = "ERROR",
                    Code = isTemplate ? "NULL_BYTE_IN_TEMPLATE" : "NULL_BYTE_IN_METADATA",
                    Message = "NUL byte detected in " + context
                });
            }
            var bidiErr = text.Where(c => BidiErrorChars.Contains(c))
                .Select(c => "U+" + ((int)c).ToString("X4", CultureInfo.InvariantCulture))
                .Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToArray();
            if (bidiErr.Length > 0) {
                findings.Add(new SecurityFinding {
                    Severity = "ERROR",
                    Code = "UNICODE_BIDI_OVERRIDE",
                    Message = "Unicode bidi override (Trojan Source) characters in " + context + ": " + string.Join(", ", bidiErr),
                    Detail = new Dictionary<string, object> { ["context"] = context, ["codepoints"] = bidiErr }
                });
            }
            var bidiWarn = text.Where(c => BidiWarnChars.Contains(c))
                .Select(c => "U+" + ((int)c).ToString("X4", CultureInfo.InvariantCulture))
                .Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToArray();
            if (bidiWarn.Length > 0 && (isTemplate || isPathKey)) {
                findings.Add(new SecurityFinding {
                    Severity = "WARN",
                    Code = "UNICODE_BIDI_MARK",
                    Message = "Unicode directional mark in " + context + ": " + string.Join(", ", bidiWarn),
                    Detail = new Dictionary<string, object> { ["context"] = context, ["codepoints"] = bidiWarn }
                });
            }
            if (DangerousCtrlRegex.IsMatch(text)) {
                findings.Add(new SecurityFinding {
                    Severity = "ERROR",
                    Code = "CONTROL_CHAR_IN_METADATA",
                    Message = "Unexpected control character in " + context
                });
            }
            if (ContainsPathTraversal(text)) {
                findings.Add(new SecurityFinding {
                    Severity = "ERROR",
                    Code = "PATH_TRAVERSAL",
                    Message = "Path traversal sequence detected in " + context
                });
            } else if (isPathKey && (
                text.StartsWith("/", StringComparison.Ordinal) ||
                WindowsAbsRegex.IsMatch(text) ||
                UncPathRegex.IsMatch(text) ||
                UrlSchemeRegex.IsMatch(text))) {
                findings.Add(new SecurityFinding {
                    Severity = "ERROR",
                    Code = "PATH_TRAVERSAL",
                    Message = "Absolute or URI path not allowed in " + context
                });
            }
        }

        sealed class Segment
        {
            internal string Kind;
            internal string Value;
        }

        sealed class JTok
        {
            internal string Kind; // "NAME" | "STR" | "NUM" | "OP" | "PUNC" | "EOF"
            internal object Value;
            internal int Pos;
        }

        static string NormalizeJinjaIdent(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            try {
                return text.Normalize(NormalizationForm.FormKC);
            } catch (ArgumentException) {
                return text;
            }
        }

        static bool IsJinjaIdentPart(string s, int index, bool isStart, out int charLen)
        {
            char ch = s[index];
            charLen = (char.IsHighSurrogate(ch) && index + 1 < s.Length && char.IsLowSurrogate(s[index + 1])) ? 2 : 1;
            if (charLen == 1 && (ch == '_' || (isStart ? char.IsLetter(ch) : char.IsLetterOrDigit(ch))))
                return true;
            string norm = NormalizeJinjaIdent(s.Substring(index, charLen));
            if (string.IsNullOrEmpty(norm)) return false;
            for (int k = 0; k < norm.Length; k++) {
                char nc = norm[k];
                bool ok = nc == '_' || (isStart && k == 0 ? char.IsLetter(nc) : char.IsLetterOrDigit(nc));
                if (!ok) return false;
            }
            return true;
        }

        static List<Segment> SplitJinjaSegments(string template, List<SecurityFinding> findings, string key)
        {
            var segments = new List<Segment>();
            int n = template.Length, i = 0, bufStart = 0;

            int FindTagEnd(int start, string closer)
            {
                if (closer == "#}") {
                    // Jinja2 comments are flat, non-nesting, and do not parse quotes, escapes, or braces:
                    // apostrophes like {#- processor's -#} must not swallow #}, and {# "fake #}{{ ... }}
                    // closes strictly at the first #}.
                    int pos = template.IndexOf("#}", start, StringComparison.Ordinal);
                    if (pos < 0) return -1;
                    // Guard pos > start so {#-#} treats '-' as opening trim, not closing trim.
                    if (pos > start && template[pos - 1] == '-') return pos - 1;
                    return pos;
                }
                int j = start;
                string quote = null;
                var stack = new Stack<char>();
                while (j < n) {
                    char ch = template[j];
                    if (quote != null) {
                        if (ch == '\\') { j += 2; continue; }
                        if (quote.Length == 3 && string.Compare(template, j, quote, 0, 3, StringComparison.Ordinal) == 0) {
                            quote = null; j += 3; continue;
                        }
                        if (quote.Length == 1 && ch == quote[0]) {
                            quote = null; j += 1; continue;
                        }
                        j++;
                        continue;
                    }
                    if (ch == '\'' || ch == '"') {
                        string triple = new string(ch, 3);
                        if (j + 3 <= n && string.Compare(template, j, triple, 0, 3, StringComparison.Ordinal) == 0) {
                            quote = triple; j += 3;
                        } else {
                            quote = ch.ToString(); j++;
                        }
                        continue;
                    }
                    if (stack.Count == 0) {
                        if (ch == '-' && j + 1 + closer.Length <= n &&
                            string.Compare(template, j + 1, closer, 0, closer.Length, StringComparison.Ordinal) == 0) {
                            return j;
                        }
                        if (j + closer.Length <= n && string.Compare(template, j, closer, 0, closer.Length, StringComparison.Ordinal) == 0)
                            return j;
                    }
                    if (ch == '(' || ch == '[' || ch == '{') {
                        stack.Push(ch);
                        j++;
                        continue;
                    }
                    if (ch == ')' || ch == ']' || ch == '}') {
                        char expected = ch == ')' ? '(' : (ch == ']' ? '[' : '{');
                        if (stack.Count > 0 && stack.Peek() == expected) stack.Pop();
                        j++;
                        continue;
                    }
                    j++;
                }
                return -1;
            }

            while (i < n) {
                if (template[i] == '{' && i + 1 < n && (template[i + 1] == '{' || template[i + 1] == '%' || template[i + 1] == '#')) {
                    if (i > bufStart) segments.Add(new Segment { Kind = "text", Value = template.Substring(bufStart, i - bufStart) });
                    int tagStart = i;
                    char opener = template[i + 1];
                    string kind = opener == '{' ? "expr" : (opener == '%' ? "block" : "comment");
                    string closer = opener == '{' ? "}}" : (opener == '%' ? "%}" : "#}");
                    int innerStart = i + 2;
                    if (kind == "comment") {
                        // Consume optional opening trim marker '-' so {#-#} does not double-count it as closing trim.
                        if (innerStart < n && template[innerStart] == '-')
                            innerStart++;
                    } else if (innerStart < n && (template[innerStart] == '-' || template[innerStart] == '+')) {
                        innerStart++;
                    }
                    int end = FindTagEnd(innerStart, closer);
                    if (end < 0) {
                        findings.Add(new SecurityFinding {
                            Severity = "ERROR",
                            Code = "JINJA_UNCLOSED_TAG",
                            Message = "Unclosed Jinja '" + opener + "' tag in " + key + " at offset " + tagStart
                        });
                        segments.Add(new Segment { Kind = kind, Value = template.Substring(innerStart) });
                        return segments;
                    }
                    string segValue = template.Substring(innerStart, end - innerStart);
                    segments.Add(new Segment { Kind = kind, Value = segValue });
                    int closeSkip = (end < n && template[end] == '-') ? 3 : 2;
                    i = end + closeSkip;
                    bufStart = i;

                    if (kind == "block" && string.Equals(segValue.Trim(), "raw", StringComparison.Ordinal)) {
                        int rawStart = i;
                        var rawMatch = RawEndRegex.Match(template, rawStart);
                        if (!rawMatch.Success) {
                            findings.Add(new SecurityFinding {
                                Severity = "ERROR",
                                Code = "JINJA_UNCLOSED_TAG",
                                Message = "Unclosed Jinja 'raw' block in " + key + " at offset " + tagStart
                            });
                            if (rawStart < n)
                                segments.Add(new Segment { Kind = "text", Value = template.Substring(rawStart) });
                            return segments;
                        }
                        if (rawMatch.Index > rawStart)
                            segments.Add(new Segment { Kind = "text", Value = template.Substring(rawStart, rawMatch.Index - rawStart) });
                        i = rawMatch.Index + rawMatch.Length;
                        bufStart = i;
                    }
                    continue;
                }
                i++;
            }
            if (bufStart < n) segments.Add(new Segment { Kind = "text", Value = template.Substring(bufStart) });
            return segments;
        }

        static string DecodeJinjaString(string raw)
        {
            var sb = new StringBuilder(raw.Length);
            int i = 0, n = raw.Length;
            while (i < n) {
                char ch = raw[i];
                if (ch != '\\') { sb.Append(ch); i++; continue; }
                if (i + 1 >= n) { sb.Append('\\'); break; }
                char nxt = raw[i + 1];
                switch (nxt) {
                    case 'n': sb.Append('\n'); i += 2; break;
                    case 'r': sb.Append('\r'); i += 2; break;
                    case 't': sb.Append('\t'); i += 2; break;
                    case 'b': sb.Append('\b'); i += 2; break;
                    case 'f': sb.Append('\f'); i += 2; break;
                    case 'a': sb.Append('\a'); i += 2; break;
                    case 'v': sb.Append('\v'); i += 2; break;
                    case '\\': sb.Append('\\'); i += 2; break;
                    case '\'': sb.Append('\''); i += 2; break;
                    case '"': sb.Append('"'); i += 2; break;
                    case '\n': i += 2; break;
                    case 'x':
                        if (i + 4 <= n && int.TryParse(raw.Substring(i + 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int xv)) {
                            sb.Append((char)xv); i += 4;
                        } else { sb.Append("\\x"); i += 2; }
                        break;
                    case 'u':
                        if (i + 6 <= n && int.TryParse(raw.Substring(i + 2, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int uv)) {
                            sb.Append((char)uv); i += 6;
                        } else { sb.Append("\\u"); i += 2; }
                        break;
                    case 'U':
                        if (i + 10 <= n && int.TryParse(raw.Substring(i + 2, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int cv)) {
                            bool validScalar = cv >= 0 && cv <= 0x10FFFF && !(cv >= 0xD800 && cv <= 0xDFFF);
                            sb.Append(validScalar ? char.ConvertFromUtf32(cv) : "\uFFFD"); i += 10;
                        } else { sb.Append("\\U"); i += 2; }
                        break;
                    default:
                        if (nxt >= '0' && nxt <= '7') {
                            int j = i + 1;
                            while (j < n && j < i + 4 && raw[j] >= '0' && raw[j] <= '7') j++;
                            sb.Append((char)(Convert.ToInt32(raw.Substring(i + 1, j - i - 1), 8) & 0xFF));
                            i = j;
                        } else {
                            sb.Append(nxt);
                            i += 2;
                        }
                        break;
                }
            }
            return sb.ToString();
        }

        static List<JTok> LexJinjaExpr(string src, int maxTokens, out bool truncated)
        {
            var toks = new List<JTok>();
            int n = src.Length, i = 0;
            truncated = false;
            while (i < n) {
                if (toks.Count >= maxTokens) { truncated = true; break; }
                char ch = src[i];
                if (char.IsWhiteSpace(ch)) { i++; continue; }
                if (ch == '\'' || ch == '"') {
                    string triple = new string(ch, 3);
                    string quote = (i + 3 <= n && string.Compare(src, i, triple, 0, 3, StringComparison.Ordinal) == 0) ? triple : ch.ToString();
                    int j = i + quote.Length;
                    var raw = new StringBuilder();
                    while (j < n) {
                        if (src[j] == '\\' && j + 1 < n) { raw.Append(src, j, 2); j += 2; continue; }
                        if (j + quote.Length <= n && string.Compare(src, j, quote, 0, quote.Length, StringComparison.Ordinal) == 0) {
                            j += quote.Length; break;
                        }
                        raw.Append(src[j]); j++;
                    }
                    toks.Add(new JTok { Kind = "STR", Value = DecodeJinjaString(raw.ToString()), Pos = i });
                    i = j;
                    continue;
                }
                if (char.IsDigit(ch)) {
                    int j = i;
                    long val = 0;
                    if (ch == '0' && i + 1 < n && (src[i + 1] == 'x' || src[i + 1] == 'X' || src[i + 1] == 'b' || src[i + 1] == 'B' || src[i + 1] == 'o' || src[i + 1] == 'O')) {
                        char b = char.ToLowerInvariant(src[i + 1]);
                        j = i + 2;
                        while (j < n && (char.IsLetterOrDigit(src[j]) || src[j] == '_')) j++;
                        string num = src.Substring(i + 2, j - i - 2).Replace("_", "");
                        int radix = b == 'x' ? 16 : (b == 'b' ? 2 : 8);
                        try { val = Convert.ToInt64(num, radix); } catch { val = 0; }
                    } else {
                        while (j < n && (char.IsDigit(src[j]) || src[j] == '_')) j++;
                        string num = src.Substring(i, j - i).Replace("_", "");
                        if (!long.TryParse(num, NumberStyles.Integer, CultureInfo.InvariantCulture, out val)) val = 0;
                    }
                    toks.Add(new JTok { Kind = "NUM", Value = val, Pos = i });
                    i = j;
                    continue;
                }
                if (IsJinjaIdentPart(src, i, isStart: true, out int firstLen)) {
                    int j = i + firstLen;
                    while (j < n && IsJinjaIdentPart(src, j, isStart: false, out int nextLen))
                        j += nextLen;
                    // PEP 3131: NFKC-normalize identifiers so fullwidth evasions (e.g. \uFF3F\uFF3Fclass\uFF3F\uFF3F)
                    // collapse to canonical ASCII names before security checks.
                    string word = NormalizeJinjaIdent(src.Substring(i, j - i));
                    string kind = (word == "and" || word == "or" || word == "not" || word == "in" || word == "is") ? "OP" : "NAME";
                    toks.Add(new JTok { Kind = kind, Value = word, Pos = i });
                    i = j;
                    continue;
                }
                if (i + 1 < n) {
                    string two = src.Substring(i, 2);
                    if (two == "==" || two == "!=" || two == "<=" || two == ">=" || two == "//" || two == "**") {
                        toks.Add(new JTok { Kind = "OP", Value = two, Pos = i });
                        i += 2;
                        continue;
                    }
                }
                if ("()[]{},.:=|~+-*/%<>".IndexOf(ch) >= 0) {
                    string kind = "~+-*/%<>".IndexOf(ch) >= 0 ? "OP" : "PUNC";
                    toks.Add(new JTok { Kind = kind, Value = ch.ToString(), Pos = i });
                    i++;
                    continue;
                }
                i++;
            }
            toks.Add(new JTok { Kind = "EOF", Value = null, Pos = n });
            return toks;
        }

        abstract class AstNode { }
        sealed class ConstNode : AstNode { internal object Value; }
        sealed class NameNode : AstNode { internal string Name; }
        sealed class AttrNode : AstNode { internal AstNode Obj; internal string Attr; }
        sealed class SubscriptNode : AstNode { internal AstNode Obj; internal AstNode Key; }
        sealed class CallNode : AstNode { internal AstNode Func; internal List<AstNode> Args = new List<AstNode>(); internal Dictionary<string, AstNode> Kwargs = new Dictionary<string, AstNode>(); }
        sealed class FilterNode : AstNode { internal AstNode Expr; internal string Name; internal List<AstNode> Args = new List<AstNode>(); internal Dictionary<string, AstNode> Kwargs = new Dictionary<string, AstNode>(); }
        sealed class BinOpNode : AstNode { internal string Op; internal AstNode Left; internal AstNode Right; }
        sealed class UnaryOpNode : AstNode { internal string Op; internal AstNode Operand; }
        sealed class SeqNode : AstNode { internal List<AstNode> Items = new List<AstNode>(); }
        sealed class DictNode : AstNode { internal List<Tuple<AstNode, AstNode>> Items = new List<Tuple<AstNode, AstNode>>(); }
        sealed class CondNode : AstNode { internal AstNode Body; internal AstNode Test; internal AstNode OrElse; }

        static readonly object Undef = new object();

        sealed class JinjaExprParser
        {
            readonly List<JTok> tokens;
            int pos;
            int depth;
            const int MaxDepth = 64;
            internal bool HitLimit;

            internal JinjaExprParser(List<JTok> tokens) { this.tokens = tokens; }
            JTok Peek(int off = 0) => (pos + off >= tokens.Count) ? tokens[tokens.Count - 1] : tokens[pos + off];
            JTok Eat() { var t = Peek(); if (pos < tokens.Count - 1) pos++; return t; }
            bool Match(string kind, string val = null)
            {
                var t = Peek();
                if (t.Kind == kind && (val == null || Equals(t.Value, val))) { Eat(); return true; }
                return false;
            }
            bool Enter() { depth++; if (depth > MaxDepth) { HitLimit = true; return false; } return true; }
            void Leave() { depth--; }

            internal AstNode Parse() => ParseCond();

            AstNode ParseCond()
            {
                var node = ParseOr();
                if (Peek().Kind == "NAME" && Equals(Peek().Value, "if")) {
                    Eat();
                    var test = ParseOr();
                    AstNode orelse = null;
                    if (Peek().Kind == "NAME" && Equals(Peek().Value, "else")) {
                        Eat();
                        orelse = ParseCond();
                    }
                    return new CondNode { Body = node, Test = test, OrElse = orelse };
                }
                return node;
            }

            AstNode ParseOr()
            {
                var node = ParseAnd();
                while (Match("OP", "or")) node = new BinOpNode { Op = "or", Left = node, Right = ParseAnd() };
                return node;
            }

            AstNode ParseAnd()
            {
                var node = ParseNot();
                while (Match("OP", "and")) node = new BinOpNode { Op = "and", Left = node, Right = ParseNot() };
                return node;
            }

            AstNode ParseNot()
            {
                if (Match("OP", "not")) {
                    if (!Enter()) return new ConstNode();
                    try { return new UnaryOpNode { Op = "not", Operand = ParseNot() }; }
                    finally { Leave(); }
                }
                return ParseCmp();
            }

            AstNode ParseCmp()
            {
                var node = ParseConcat();
                while (true) {
                    var t = Peek();
                    if (t.Kind == "OP" && (Equals(t.Value, "==") || Equals(t.Value, "!=") || Equals(t.Value, "<") || Equals(t.Value, "<=") || Equals(t.Value, ">") || Equals(t.Value, ">=") || Equals(t.Value, "in") || Equals(t.Value, "is"))) {
                        string op = (string)Eat().Value;
                        if (op == "is" && Match("OP", "not")) op = "is not";
                        node = new BinOpNode { Op = op, Left = node, Right = ParseConcat() };
                    } else if (t.Kind == "OP" && Equals(t.Value, "not") && Peek(1).Kind == "OP" && Equals(Peek(1).Value, "in")) {
                        Eat(); Eat();
                        node = new BinOpNode { Op = "not in", Left = node, Right = ParseConcat() };
                    } else break;
                }
                return node;
            }

            AstNode ParseConcat()
            {
                var node = ParseAdd();
                while (Match("OP", "~")) node = new BinOpNode { Op = "~", Left = node, Right = ParseAdd() };
                return node;
            }

            AstNode ParseAdd()
            {
                var node = ParseMul();
                while (Peek().Kind == "OP" && (Equals(Peek().Value, "+") || Equals(Peek().Value, "-"))) {
                    string op = (string)Eat().Value;
                    node = new BinOpNode { Op = op, Left = node, Right = ParseMul() };
                }
                return node;
            }

            AstNode ParseMul()
            {
                var node = ParseUnary();
                while (Peek().Kind == "OP" && (Equals(Peek().Value, "*") || Equals(Peek().Value, "/") || Equals(Peek().Value, "//") || Equals(Peek().Value, "%"))) {
                    string op = (string)Eat().Value;
                    node = new BinOpNode { Op = op, Left = node, Right = ParseUnary() };
                }
                return node;
            }

            AstNode ParseUnary()
            {
                if (Peek().Kind == "OP" && (Equals(Peek().Value, "+") || Equals(Peek().Value, "-"))) {
                    string op = (string)Eat().Value;
                    if (!Enter()) return new ConstNode();
                    try { return new UnaryOpNode { Op = op, Operand = ParseUnary() }; }
                    finally { Leave(); }
                }
                return ParsePow();
            }

            AstNode ParsePow()
            {
                var node = ParsePostfix();
                if (Match("OP", "**")) {
                    if (!Enter()) return new ConstNode();
                    try { node = new BinOpNode { Op = "**", Left = node, Right = ParseUnary() }; }
                    finally { Leave(); }
                }
                return node;
            }

            void ParseArgs(List<AstNode> args, Dictionary<string, AstNode> kwargs)
            {
                while (Peek().Kind != "EOF" && !(Peek().Kind == "PUNC" && Equals(Peek().Value, ")"))) {
                    if (Peek().Kind == "NAME" && Peek(1).Kind == "PUNC" && Equals(Peek(1).Value, "=")) {
                        string k = (string)Eat().Value;
                        Eat();
                        kwargs[k] = ParseCond();
                    } else {
                        args.Add(ParseCond());
                    }
                    if (!Match("PUNC", ",")) break;
                }
                Match("PUNC", ")");
            }

            AstNode ParsePostfix()
            {
                var node = ParsePrimary();
                while (true) {
                    var t = Peek();
                    if (t.Kind == "PUNC" && Equals(t.Value, ".")) {
                        Eat();
                        var nxt = Peek();
                        if (nxt.Kind == "NAME") node = new AttrNode { Obj = node, Attr = (string)Eat().Value };
                        else if (nxt.Kind == "NUM") node = new SubscriptNode { Obj = node, Key = new ConstNode { Value = Eat().Value } };
                        else break;
                    } else if (t.Kind == "PUNC" && Equals(t.Value, "[")) {
                        Eat();
                        AstNode idx = Match("PUNC", ":")
                            ? (!(Peek().Kind == "PUNC" && Equals(Peek().Value, "]")) ? ParseCond() : new ConstNode())
                            : ParseCond();
                        while (Peek().Kind != "EOF" && !(Peek().Kind == "PUNC" && Equals(Peek().Value, "]"))) Eat();
                        Match("PUNC", "]");
                        node = new SubscriptNode { Obj = node, Key = idx };
                    } else if (t.Kind == "PUNC" && Equals(t.Value, "(")) {
                        Eat();
                        var call = new CallNode { Func = node };
                        ParseArgs(call.Args, call.Kwargs);
                        node = call;
                    } else if (t.Kind == "PUNC" && Equals(t.Value, "|")) {
                        Eat();
                        string fname = Peek().Kind == "NAME" ? (string)Eat().Value : "";
                        var flt = new FilterNode { Expr = node, Name = fname };
                        if (Match("PUNC", "(")) ParseArgs(flt.Args, flt.Kwargs);
                        node = flt;
                    } else break;
                }
                return node;
            }

            AstNode ParsePrimary()
            {
                if (!Enter()) return new ConstNode();
                try {
                    var t = Peek();
                    if (t.Kind == "STR" || t.Kind == "NUM") { Eat(); return new ConstNode { Value = t.Value }; }
                    if (t.Kind == "NAME") {
                        Eat();
                        string name = (string)t.Value;
                        if (name == "true" || name == "True") return new ConstNode { Value = true };
                        if (name == "false" || name == "False") return new ConstNode { Value = false };
                        if (name == "none" || name == "None") return new ConstNode { Value = null };
                        return new NameNode { Name = name };
                    }
                    if (t.Kind == "PUNC" && Equals(t.Value, "(")) {
                        Eat();
                        var items = new List<AstNode>();
                        while (Peek().Kind != "EOF" && !(Peek().Kind == "PUNC" && Equals(Peek().Value, ")"))) {
                            items.Add(ParseCond());
                            if (!Match("PUNC", ",")) break;
                        }
                        Match("PUNC", ")");
                        return items.Count == 1 ? items[0] : new SeqNode { Items = items };
                    }
                    if (t.Kind == "PUNC" && Equals(t.Value, "[")) {
                        Eat();
                        var items = new List<AstNode>();
                        while (Peek().Kind != "EOF" && !(Peek().Kind == "PUNC" && Equals(Peek().Value, "]"))) {
                            items.Add(ParseCond());
                            if (!Match("PUNC", ",")) break;
                        }
                        Match("PUNC", "]");
                        return new SeqNode { Items = items };
                    }
                    if (t.Kind == "PUNC" && Equals(t.Value, "{")) {
                        Eat();
                        var d = new DictNode();
                        while (Peek().Kind != "EOF" && !(Peek().Kind == "PUNC" && Equals(Peek().Value, "}"))) {
                            var k = ParseCond();
                            var v = Match("PUNC", ":") ? ParseCond() : new ConstNode();
                            d.Items.Add(Tuple.Create(k, v));
                            if (!Match("PUNC", ",")) break;
                        }
                        Match("PUNC", "}");
                        return d;
                    }
                    Eat();
                    return new ConstNode();
                } finally { Leave(); }
            }
        }

        static object FoldConst(AstNode node, Dictionary<string, object> env)
        {
            if (node is ConstNode cn) return cn.Value;
            if (node is NameNode nn) return env.TryGetValue(nn.Name, out object v) ? v : Undef;
            if (node is SeqNode sn) {
                var vals = new object[sn.Items.Count];
                for (int i = 0; i < sn.Items.Count; i++) {
                    vals[i] = FoldConst(sn.Items[i], env);
                    if (ReferenceEquals(vals[i], Undef)) return Undef;
                }
                return vals;
            }
            if (node is UnaryOpNode u) {
                object v = FoldConst(u.Operand, env);
                if (ReferenceEquals(v, Undef)) return Undef;
                if (u.Op == "-" && v is long lv) return -lv;
                if (u.Op == "+" && v is long lv2) return lv2;
                if (u.Op == "not") return !(v is bool b ? b : v != null);
                return Undef;
            }
            if (node is BinOpNode bo) {
                object lv = FoldConst(bo.Left, env);
                object rv = FoldConst(bo.Right, env);
                if (ReferenceEquals(lv, Undef) || ReferenceEquals(rv, Undef)) return Undef;
                if (bo.Op == "~") {
                    string s = Convert.ToString(lv, CultureInfo.InvariantCulture) + Convert.ToString(rv, CultureInfo.InvariantCulture);
                    return s.Length <= 4096 ? (object)s : Undef;
                }
                if (bo.Op == "+") {
                    if (lv is string ls && rv is string rs)
                        return ls.Length + rs.Length <= 4096 ? (object)(ls + rs) : Undef;
                    if (lv is long ll && rv is long rl) return ll + rl;
                }
                if (bo.Op == "-" && lv is long ll2 && rv is long rl2) return ll2 - rl2;
                if (bo.Op == "*") {
                    if (lv is string ls && rv is long rl && rl >= 0) {
                        if (ls.Length == 0 || rl == 0) return "";
                        if (rl <= 4096L / ls.Length)
                            return string.Concat(Enumerable.Repeat(ls, (int)rl));
                        return Undef;
                    }
                    if (rv is string rs && lv is long ll && ll >= 0) {
                        if (rs.Length == 0 || ll == 0) return "";
                        if (ll <= 4096L / rs.Length)
                            return string.Concat(Enumerable.Repeat(rs, (int)ll));
                        return Undef;
                    }
                    if (lv is long l1 && rv is long l2) return l1 * l2;
                }
                return Undef;
            }
            if (node is FilterNode fn) {
                object b = FoldConst(fn.Expr, env);
                if (ReferenceEquals(b, Undef)) return Undef;
                if (fn.Name == "reverse" && b is string bs) {
                    char[] chars = bs.ToCharArray();
                    Array.Reverse(chars);
                    return new string(chars);
                }
                if (fn.Name == "lower" && b is string bl) return bl.ToLowerInvariant();
                if (fn.Name == "upper" && b is string bu) return bu.ToUpperInvariant();
                if (fn.Name == "join" && b is object[] arr && arr.All(x => x is string)) {
                    object sepObj = fn.Args.Count > 0 ? FoldConst(fn.Args[0], env) : "";
                    if (sepObj is string sep) {
                        string joined = string.Join(sep, arr.Cast<string>());
                        return joined.Length <= 4096 ? (object)joined : Undef;
                    }
                }
                if (fn.Name == "replace" && b is string br && fn.Args.Count >= 2) {
                    object oldO = FoldConst(fn.Args[0], env);
                    object newO = FoldConst(fn.Args[1], env);
                    if (oldO is string oldS && newO is string newS && oldS.Length > 0) {
                        string rep = br.Replace(oldS, newS);
                        return rep.Length <= 4096 ? (object)rep : Undef;
                    }
                }
                return Undef;
            }
            if (node is CallNode call && call.Func is NameNode cfn && cfn.Name == "chr" && call.Args.Count == 1) {
                object cpObj = FoldConst(call.Args[0], env);
                if (cpObj is long cp && cp >= 0 && cp <= 0x10FFFF && !(cp >= 0xD800 && cp <= 0xDFFF))
                    return char.ConvertFromUtf32((int)cp);
            }
            if (node is CallNode mcall && mcall.Func is AttrNode attr) {
                object baseObj = FoldConst(attr.Obj, env);
                if (baseObj is string bs) {
                    if (attr.Attr == "join" && mcall.Args.Count == 1) {
                        object seq = FoldConst(mcall.Args[0], env);
                        if (seq is object[] arr && arr.All(x => x is string)) {
                            string joined = string.Join(bs, arr.Cast<string>());
                            return joined.Length <= 4096 ? (object)joined : Undef;
                        }
                    }
                    if (attr.Attr == "replace" && mcall.Args.Count >= 2) {
                        object oldO = FoldConst(mcall.Args[0], env);
                        object newO = FoldConst(mcall.Args[1], env);
                        if (oldO is string oldS && newO is string newS && oldS.Length > 0) {
                            string rep = bs.Replace(oldS, newS);
                            return rep.Length <= 4096 ? (object)rep : Undef;
                        }
                    }
                    if (attr.Attr == "lower" && mcall.Args.Count == 0) return bs.ToLowerInvariant();
                    if (attr.Attr == "upper" && mcall.Args.Count == 0) return bs.ToUpperInvariant();
                }
            }
            return Undef;
        }

        sealed class MacroFrame
        {
            internal string Name;
            internal int BaseIfDepth;
            internal int BaseLoopDepth;
        }

        static bool IsDangerousDunder(object val)
        {
            if (!(val is string raw)) return false;
            string s = NormalizeJinjaIdent(raw);
            return ForbiddenDunders.Contains(s) ||
                   DunderRegex.IsMatch(s) ||
                   s.StartsWith("_TemplateReference__", StringComparison.Ordinal);
        }

        static bool IsDangerousRuntimeAttr(object val)
        {
            return val is string raw && DangerousRuntimeAttrs.Contains(NormalizeJinjaIdent(raw));
        }

        public SecurityFinding[] AnalyzeJinjaTemplate(string template, string key = "tokenizer.chat_template", PreflightLimits limits = null)
        {
            var lim = limits ?? new PreflightLimits();
            var findings = new List<SecurityFinding>();
            if (template == null) return findings.ToArray();

            ScanTextHygiene(template, key, findings, isTemplate: true, isPathKey: false);
            int byteLen = Encoding.UTF8.GetByteCount(template);
            if (byteLen > lim.MaxTemplateBytes) {
                findings.Add(new SecurityFinding {
                    Severity = "ERROR",
                    Code = "JINJA_TEMPLATE_TOO_LARGE",
                    Message = key + " exceeds max template size (" + byteLen + " > " + lim.MaxTemplateBytes + " bytes)"
                });
                return findings.ToArray();
            }

            var segments = SplitJinjaSegments(template, findings, key);
            var env = new Dictionary<string, object>(StringComparer.Ordinal);
            var macroStack = new Stack<MacroFrame>();
            var macroHasParams = new Dictionary<string, bool>(StringComparer.Ordinal);
            var macroEdges = new Dictionary<string, Dictionary<string, bool>>(StringComparer.Ordinal);
            int loopDepth = 0;
            int ifDepth = 0;
            int totalTokens = 0;
            var seen = new HashSet<string>(StringComparer.Ordinal);

            void Add(string sev, string code, string msg)
            {
                string sig = code + "\0" + msg;
                if (!seen.Add(sig)) return;
                findings.Add(new SecurityFinding { Severity = sev, Code = code, Message = msg, Detail = new Dictionary<string, object> { ["key"] = key } });
            }

            void RecordMacroCall(string callee, bool inCondExpr)
            {
                if (macroStack.Count == 0) return;
                var frame = macroStack.Peek();
                bool guarded = inCondExpr || ifDepth > frame.BaseIfDepth || loopDepth > frame.BaseLoopDepth;
                if (!macroEdges.TryGetValue(frame.Name, out var edges)) {
                    edges = new Dictionary<string, bool>(StringComparer.Ordinal);
                    macroEdges[frame.Name] = edges;
                }
                if (!edges.TryGetValue(callee, out bool prevGuarded))
                    edges[callee] = guarded;
                else
                    edges[callee] = prevGuarded && guarded;
            }

            void Walk(AstNode node, bool inDefaultContext, bool inCondExpr = false)
            {
                if (node == null) return;
                if (node is ConstNode cn) {
                    if (cn.Value is string s) {
                        if (IsDangerousDunder(s))
                            Add("ERROR", "JINJA_DUNDER_ACCESS", "Forbidden dunder literal '" + s + "' in " + key);
                        if (inDefaultContext && SystemInjectionRegex.IsMatch(s))
                            Add("ERROR", "TEMPLATE_PROMPT_INJECTION", "Special control token injected inside default/fallback string in " + key);
                    }
                    return;
                }
                if (node is NameNode nn) {
                    string nname = NormalizeJinjaIdent(nn.Name);
                    RecordMacroCall(nname, inCondExpr);
                    if (ForbiddenGlobals.Contains(nname))
                        Add("ERROR", "JINJA_FORBIDDEN_GLOBAL", "Forbidden global '" + nname + "' referenced in " + key);
                    else if (CodecModules.Contains(nname))
                        Add("ERROR", "JINJA_DANGEROUS_CODEC", "Forbidden encoder/codec module '" + nname + "' referenced in " + key);
                    else if (IsDangerousDunder(nname))
                        Add("ERROR", "JINJA_DUNDER_ACCESS", "Forbidden dunder identifier '" + nname + "' in " + key);
                    return;
                }
                if (node is AttrNode an) {
                    string aname = NormalizeJinjaIdent(an.Attr);
                    if (IsDangerousDunder(aname) || IsDangerousRuntimeAttr(aname))
                        Add("ERROR", "JINJA_DUNDER_ACCESS", "Forbidden dunder attribute '." + aname + "' in " + key);
                    if (an.Obj is NameNode on && NormalizeJinjaIdent(on.Name) == "namespace" && aname.StartsWith("_", StringComparison.Ordinal))
                        Add("ERROR", "JINJA_FORBIDDEN_GLOBAL", "Forbidden attribute access on namespace: '." + aname + "' in " + key);
                    if (aname == "format" || aname == "format_map") {
                        object bv = FoldConst(an.Obj, env);
                        if (bv is string bs && FormatTraversalRegex.IsMatch(bs))
                            Add("ERROR", "JINJA_FORMAT_ABUSE", "Format-string attribute traversal via '." + aname + "()' in " + key);
                        else if (ReferenceEquals(bv, Undef))
                            Add("WARN", "JINJA_FORMAT_ABUSE", "Dynamic '." + aname + "()' call in " + key);
                    }
                    Walk(an.Obj, inDefaultContext, inCondExpr);
                    return;
                }
                if (node is SubscriptNode sn) {
                    object kv = FoldConst(sn.Key, env);
                    if (IsDangerousDunder(kv))
                        Add("ERROR", "JINJA_DUNDER_ACCESS", "Forbidden dunder subscript ['" + NormalizeJinjaIdent((string)kv) + "'] in " + key);
                    else if (IsDangerousRuntimeAttr(kv))
                        Add("ERROR", "JINJA_DUNDER_ACCESS", "Forbidden dangerous attribute subscript ['" + NormalizeJinjaIdent((string)kv) + "'] in " + key);
                    Walk(sn.Obj, inDefaultContext, inCondExpr);
                    Walk(sn.Key, inDefaultContext, inCondExpr);
                    return;
                }
                if (node is FilterNode fn) {
                    string fname = NormalizeJinjaIdent(fn.Name);
                    if (fname == "attr") {
                        object arg = fn.Args.Count > 0 ? FoldConst(fn.Args[0], env) : Undef;
                        if (IsDangerousDunder(arg) || IsDangerousRuntimeAttr(arg))
                            Add("ERROR", "JINJA_ATTR_FILTER", "Forbidden '|attr(\"" + NormalizeJinjaIdent((string)arg) + "\")' dunder access in " + key);
                        else if (ReferenceEquals(arg, Undef))
                            Add("ERROR", "JINJA_ATTR_FILTER", "Dynamic '|attr(...)' filter call in " + key);
                        else if (arg is string astr && NormalizeJinjaIdent(astr).StartsWith("_", StringComparison.Ordinal))
                            Add("ERROR", "JINJA_ATTR_FILTER", "Private attribute '|attr(\"" + NormalizeJinjaIdent(astr) + "\")' in " + key);
                        else
                            Add("WARN", "JINJA_ATTR_FILTER", "Use of '|attr(...)' filter in " + key);
                    } else if (AttrSelectingFilters.Contains(fname)) {
                        foreach (var kw in fn.Kwargs) {
                            if (NormalizeJinjaIdent(kw.Key) == "attribute") {
                                object attrVal = FoldConst(kw.Value, env);
                                if (IsDangerousDunder(attrVal) || IsDangerousRuntimeAttr(attrVal))
                                    Add("ERROR", "JINJA_DUNDER_ACCESS", "Forbidden '|" + fname + "(attribute=\"" + NormalizeJinjaIdent((string)attrVal) + "\")' in " + key);
                                else if (ReferenceEquals(attrVal, Undef))
                                    Add("ERROR", "JINJA_ATTR_FILTER", "Dynamic '|" + fname + "(attribute=...)' in " + key);
                                else if (attrVal is string astr && NormalizeJinjaIdent(astr).StartsWith("_", StringComparison.Ordinal))
                                    Add("ERROR", "JINJA_DUNDER_ACCESS", "Private '|" + fname + "(attribute=\"" + NormalizeJinjaIdent(astr) + "\")' in " + key);
                            }
                        }
                        foreach (var a in fn.Args) {
                            object aval = FoldConst(a, env);
                            if (IsDangerousDunder(aval) || IsDangerousRuntimeAttr(aval))
                                Add("ERROR", "JINJA_DUNDER_ACCESS", "Forbidden attribute string '" + NormalizeJinjaIdent((string)aval) + "' passed to '|" + fname + "' in " + key);
                        }
                    } else if (fname == "format") {
                        object fmtVal = FoldConst(fn.Expr, env);
                        if (fmtVal is string fstr && FormatTraversalRegex.IsMatch(fstr))
                            Add("ERROR", "JINJA_FORMAT_ABUSE", "Format-string attribute traversal via '|format' in " + key);
                    }
                    if (FilterArgFilters.Contains(fname) && fn.Args.Count > 0) {
                        object firstArg = FoldConst(fn.Args[0], env);
                        if (firstArg is string fs) {
                            string normF = NormalizeJinjaIdent(fs);
                            if (normF == "attr")
                                Add("ERROR", "JINJA_ATTR_FILTER", "Disallowed dynamic filter 'attr' passed to '|" + fname + "' in " + key);
                            else if (normF == "format")
                                Add("ERROR", "JINJA_FORMAT_ABUSE", "Disallowed dynamic filter 'format' passed to '|" + fname + "' in " + key);
                        }
                    }
                    if (fname == "eval" || fname == "exec" || CodecModules.Contains(fname))
                        Add("ERROR", "JINJA_DANGEROUS_CODEC", "Forbidden filter '|" + fname + "' in " + key);
                    bool childDef = inDefaultContext || fname == "default" || fname == "d";
                    Walk(fn.Expr, inDefaultContext, inCondExpr);
                    foreach (var a in fn.Args) Walk(a, childDef, inCondExpr);
                    foreach (var v in fn.Kwargs.Values) Walk(v, childDef, inCondExpr);
                    return;
                }
                if (node is CallNode call) {
                    if (call.Func is NameNode cfn) {
                        string cname = NormalizeJinjaIdent(cfn.Name);
                        RecordMacroCall(cname, inCondExpr);
                        if (cname == "range" && call.Args.Count > 0) {
                            var vals = call.Args.Select(a => FoldConst(a, env)).ToArray();
                            if (vals.All(v => v is long)) {
                                long start = vals.Length == 1 ? 0 : (long)vals[0];
                                long stop = vals.Length == 1 ? (long)vals[0] : (long)vals[1];
                                long step = vals.Length >= 3 ? ((long)vals[2] == 0 ? 1 : (long)vals[2]) : 1;
                                ulong span = 0;
                                if (step > 0 && stop > start) {
                                    ulong dist = unchecked((ulong)stop - (ulong)start);
                                    ulong ustep = (ulong)step;
                                    span = dist / ustep + (dist % ustep != 0 ? 1UL : 0UL);
                                } else if (step < 0 && start > stop) {
                                    ulong dist = unchecked((ulong)start - (ulong)stop);
                                    ulong ustep = unchecked(0UL - (ulong)step);
                                    span = dist / ustep + (dist % ustep != 0 ? 1UL : 0UL);
                                }
                                if (span > (ulong)lim.MaxRangeIters)
                                    Add("ERROR", "JINJA_DOS_LOOP", "range() iteration bomb (" + span + " > " + lim.MaxRangeIters + ") in " + key);
                            }
                        } else if (cname == "eval" || cname == "exec" || cname == "compile" || cname == "open" || cname == "__import__") {
                            Add("ERROR", "JINJA_FORBIDDEN_GLOBAL", "Forbidden call '" + cname + "()' in " + key);
                        } else if (CodecModules.Contains(cname)) {
                            Add("ERROR", "JINJA_DANGEROUS_CODEC", "Forbidden encoder/codec call '" + cname + "()' in " + key);
                        } else if (cname == "format" || cname == "format_map") {
                            Add("ERROR", "JINJA_FORMAT_ABUSE", "Forbidden call '" + cname + "()' in " + key);
                        }
                    }
                    if (call.Func is AttrNode cattr && NormalizeJinjaIdent(cattr.Attr) == "decode") {
                        foreach (var a in call.Args) {
                            object enc = FoldConst(a, env);
                            if (enc is string es) {
                                string low = NormalizeJinjaIdent(es).ToLowerInvariant();
                                if (low == "base64" || low == "rot_13" || low == "rot13" || low == "hex" || low == "zlib" || low == "raw_unicode_escape" || low == "unicode_escape")
                                    Add("ERROR", "JINJA_DANGEROUS_CODEC", "Suspicious codec decode('" + es + "') in " + key);
                            }
                        }
                    }
                    Walk(call.Func, inDefaultContext, inCondExpr);
                    foreach (var a in call.Args) Walk(a, inDefaultContext, inCondExpr);
                    foreach (var v in call.Kwargs.Values) Walk(v, inDefaultContext, inCondExpr);
                    return;
                }
                if (node is BinOpNode bo) {
                    if (bo.Op == "*") {
                        object lv = FoldConst(bo.Left, env);
                        object rv = FoldConst(bo.Right, env);
                        if (lv is string ls && rv is long rl && rl > 0 && ls.Length * (double)rl > lim.MaxRepeatChars)
                            Add("ERROR", "JINJA_DOS_ALLOC", "Sequence repetition DoS in " + key);
                        else if (rv is string rs && lv is long ll && ll > 0 && rs.Length * (double)ll > lim.MaxRepeatChars)
                            Add("ERROR", "JINJA_DOS_ALLOC", "Sequence repetition DoS in " + key);
                    } else if (bo.Op == "~" || bo.Op == "+") {
                        object folded = FoldConst(bo, env);
                        if (IsDangerousDunder(folded) || IsDangerousRuntimeAttr(folded))
                            Add("ERROR", "JINJA_DUNDER_ACCESS", "Obfuscated dunder via string concat '" + NormalizeJinjaIdent((string)folded) + "' in " + key);
                        else if (bo.Op == "~" && folded is string fs) {
                            string normFs = NormalizeJinjaIdent(fs);
                            if (ForbiddenGlobals.Contains(normFs) || CodecModules.Contains(normFs))
                                Add("ERROR", "JINJA_FORBIDDEN_GLOBAL", "Obfuscated forbidden symbol via concat '" + normFs + "' in " + key);
                        }
                    }
                    Walk(bo.Left, inDefaultContext, inCondExpr);
                    Walk(bo.Right, inDefaultContext, inCondExpr);
                    return;
                }
                if (node is UnaryOpNode uo) { Walk(uo.Operand, inDefaultContext, inCondExpr); return; }
                if (node is SeqNode sq) { foreach (var x in sq.Items) Walk(x, inDefaultContext, inCondExpr); return; }
                if (node is DictNode dn) { foreach (var kv in dn.Items) { Walk(kv.Item1, inDefaultContext, inCondExpr); Walk(kv.Item2, inDefaultContext, inCondExpr); } return; }
                if (node is CondNode cd) { Walk(cd.Test, inDefaultContext, inCondExpr); Walk(cd.Body, inDefaultContext, true); Walk(cd.OrElse, inDefaultContext, true); }
            }

            AstNode ParseAndWalk(string exprSrc, bool inDefaultContext)
            {
                var toks = LexJinjaExpr(exprSrc, Math.Max(1, lim.MaxTemplateTokens - totalTokens), out bool trunc);
                totalTokens += toks.Count;
                if (trunc || totalTokens > lim.MaxTemplateTokens) {
                    Add("ERROR", "JINJA_DOS_COMPLEXITY", key + " exceeds max Jinja token budget (" + lim.MaxTemplateTokens + ")");
                    return null;
                }
                var parser = new JinjaExprParser(toks);
                var ast = parser.Parse();
                if (parser.HitLimit) Add("ERROR", "JINJA_DOS_COMPLEXITY", key + " exceeds max expression nesting depth");
                Walk(ast, inDefaultContext);
                return ast;
            }

            foreach (var seg in segments) {
                if (seg.Kind == "expr") {
                    ParseAndWalk(seg.Value, false);
                } else if (seg.Kind == "block") {
                    string stripped = seg.Value.Trim();
                    if (stripped.Length == 0) continue;
                    var m = Regex.Match(stripped, @"^(\S+)(?:\s+([\s\S]*))?$");
                    string kw = NormalizeJinjaIdent(m.Groups[1].Value);
                    string rest = m.Groups[2].Success ? m.Groups[2].Value : "";
                    if (UnsafeBlockKeywords.Contains(kw)) {
                        Add("ERROR", "JINJA_UNSAFE_BLOCK", "Unsafe Jinja directive '{% " + kw + " ... %}' in " + key);
                        continue;
                    }
                    if (kw == "set") {
                        var sm = Regex.Match(rest, @"^([A-Za-z_][A-Za-z0-9_.]*)\s*=\s*([\s\S]+)$");
                        if (sm.Success) {
                            string lhs = sm.Groups[1].Value, rhs = sm.Groups[2].Value;
                            bool isSysDefault = Regex.IsMatch(lhs, @"(?:^|\.)(?:system|default_sys|default_system|sys_prompt|system_prompt)\b", RegexOptions.IgnoreCase);
                            var rhsNode = ParseAndWalk(rhs, isSysDefault);
                            if (!lhs.Contains(".") && rhsNode != null) {
                                object folded = FoldConst(rhsNode, env);
                                if (!ReferenceEquals(folded, Undef) && env.Count < 512) {
                                    env[lhs] = folded;
                                    if (IsDangerousDunder(folded))
                                        Add("ERROR", "JINJA_DUNDER_ACCESS", "Variable '" + lhs + "' assigned forbidden dunder '" + folded + "' in " + key);
                                }
                            }
                        } else if (rest.Length > 0) ParseAndWalk(rest, false);
                    } else if (kw == "for") {
                        var fm = Regex.Match(rest, @"^[\s\S]+?\bin\s+([\s\S]+)$");
                        ParseAndWalk(fm.Success ? fm.Groups[1].Value : rest, false);
                        loopDepth++;
                        if (loopDepth > lim.MaxLoopDepth)
                            Add("ERROR", "JINJA_DOS_NESTING", "Excessive loop nesting depth (" + loopDepth + " > " + lim.MaxLoopDepth + ") in " + key);
                    } else if (kw == "endfor") {
                        loopDepth = Math.Max(0, loopDepth - 1);
                    } else if (kw == "if") {
                        if (rest.Length > 0) ParseAndWalk(rest, false);
                        ifDepth++;
                    } else if (kw == "elif") {
                        if (rest.Length > 0) ParseAndWalk(rest, false);
                    } else if (kw == "endif") {
                        ifDepth = Math.Max(0, ifDepth - 1);
                    } else if (kw == "macro") {
                        var mm = Regex.Match(rest, @"^([A-Za-z_][A-Za-z0-9_]*)\s*\(([\s\S]*)\)");
                        if (!mm.Success)
                            mm = Regex.Match(rest, @"^([A-Za-z_][A-Za-z0-9_]*)\s*\(");
                        if (mm.Success) {
                            string mname = mm.Groups[1].Value;
                            bool hasParams = mm.Groups.Count > 2 && !string.IsNullOrWhiteSpace(mm.Groups[2].Value);
                            macroHasParams[mname] = hasParams;
                            macroStack.Push(new MacroFrame {
                                Name = mname,
                                BaseIfDepth = ifDepth,
                                BaseLoopDepth = loopDepth
                            });
                            if (!macroEdges.ContainsKey(mname))
                                macroEdges[mname] = new Dictionary<string, bool>(StringComparer.Ordinal);
                        }
                    } else if (kw == "endmacro") {
                        if (macroStack.Count > 0) macroStack.Pop();
                    } else if ((kw == "with" || kw == "filter" || kw == "call") && rest.Length > 0) {
                        ParseAndWalk(rest, false);
                    }
                }
            }

            // Detect macro recursion (allowlisting bounded schema-formatting macros format_parameters / format_argument)
            var visiting = new HashSet<string>(StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var callPath = new List<string>();
            var cycles = new List<string>();
            bool IsAllowlistedBoundedCycle(int startIdx, string targetNode)
            {
                for (int idx = startIdx; idx < callPath.Count; idx++) {
                    string nodeName = callPath[idx];
                    if (!AllowedBoundedRecursiveSchemaMacros.Contains(nodeName)) return false;
                    if (!macroHasParams.TryGetValue(nodeName, out bool hasParams) || !hasParams) return false;
                    string nextNode = (idx + 1 < callPath.Count) ? callPath[idx + 1] : targetNode;
                    if (!macroEdges.TryGetValue(nodeName, out var edges) || !edges.TryGetValue(nextNode, out bool guarded) || !guarded)
                        return false;
                }
                return true;
            }
            void Dfs(string name)
            {
                visiting.Add(name);
                callPath.Add(name);
                if (macroEdges.TryGetValue(name, out var targets)) {
                    foreach (string tgt in targets.Keys) {
                        if (visiting.Contains(tgt)) {
                            int startIdx = callPath.IndexOf(tgt);
                            if (startIdx < 0 || !IsAllowlistedBoundedCycle(startIdx, tgt))
                                cycles.Add(name + "->" + tgt);
                        } else if (macroEdges.ContainsKey(tgt) && !visited.Contains(tgt)) {
                            Dfs(tgt);
                        }
                    }
                }
                callPath.RemoveAt(callPath.Count - 1);
                visiting.Remove(name);
                visited.Add(name);
            }
            foreach (string mname in macroEdges.Keys)
                if (!visited.Contains(mname)) Dfs(mname);
            if (cycles.Count > 0)
                Add("ERROR", "JINJA_MACRO_RECURSION", "Macro recursion detected in " + key + ": " + string.Join(", ", cycles));

            return findings.ToArray();
        }

        // -------------------------------------------------------------------
        // Binary GGUF reader & security verifier
        // -------------------------------------------------------------------

        static bool StartsWithBytes(byte[] buf, int offset, byte[] sig)
        {
            if (offset + sig.Length > buf.Length) return false;
            for (int i = 0; i < sig.Length; i++)
                if (buf[offset + i] != sig[i]) return false;
            return true;
        }

        static int IndexOfBytes(byte[] buf, byte[] sig, int start = 0)
        {
            for (int i = start; i <= buf.Length - sig.Length; i++) {
                bool match = true;
                for (int j = 0; j < sig.Length; j++) {
                    if (buf[i + j] != sig[j]) { match = false; break; }
                }
                if (match) return i;
            }
            return -1;
        }

        static void CheckPolyglotBytes(byte[] buf, List<SecurityFinding> findings, string codePrefix, string label)
        {
            if (buf == null || buf.Length == 0) return;
            if (buf.Length >= 2 && buf[0] == (byte)'M' && buf[1] == (byte)'Z') {
                findings.Add(new SecurityFinding {
                    Severity = "ERROR",
                    Code = codePrefix == "EOF_OVERLAY" ? "EOF_OVERLAY_PE" : codePrefix + "_PE",
                    Message = "Windows PE/MZ executable header detected in " + label
                });
                return;
            }
            foreach (var spec in PolyglotMagic) {
                if (StartsWithBytes(buf, 0, spec.Item1)) {
                    string[] parts = spec.Item2.Split('_');
                    string finalCode = codePrefix == "EOF_OVERLAY" ? spec.Item2 : codePrefix + "_" + parts[parts.Length - 1];
                    findings.Add(new SecurityFinding { Severity = "ERROR", Code = finalCode, Message = spec.Item3 + " (" + label + ")" });
                    return;
                }
            }
            int nonZero = 0;
            while (nonZero < buf.Length && buf[nonZero] == 0) nonZero++;
            if (nonZero > 0 && nonZero < buf.Length) {
                if (nonZero + 1 < buf.Length && buf[nonZero] == (byte)'M' && buf[nonZero + 1] == (byte)'Z') {
                    findings.Add(new SecurityFinding { Severity = "ERROR", Code = "EOF_OVERLAY_PE", Message = "Windows PE/MZ executable header after padding in " + label });
                    return;
                }
                foreach (var spec in PolyglotMagic) {
                    if (StartsWithBytes(buf, nonZero, spec.Item1)) {
                        findings.Add(new SecurityFinding { Severity = "ERROR", Code = spec.Item2, Message = spec.Item3 + " after padding (" + label + ")" });
                        return;
                    }
                }
            }
            if (IndexOfBytes(buf, new byte[] { 0x50, 0x4B, 0x03, 0x04 }) >= 0) {
                findings.Add(new SecurityFinding { Severity = "ERROR", Code = "EOF_OVERLAY_ZIP", Message = "Embedded ZIP/PK header in " + label });
                return;
            }
            if (IndexOfBytes(buf, new byte[] { 0x7F, 0x45, 0x4C, 0x46 }) >= 0) {
                findings.Add(new SecurityFinding { Severity = "ERROR", Code = "EOF_OVERLAY_ELF", Message = "Embedded ELF header in " + label });
                return;
            }
            int mzIdx = IndexOfBytes(buf, new byte[] { (byte)'M', (byte)'Z' });
            if (mzIdx >= 0) {
                int peIdx = IndexOfBytes(buf, new byte[] { (byte)'P', (byte)'E', 0, 0 }, mzIdx);
                if (peIdx >= 0 && peIdx - mzIdx < 1024) {
                    findings.Add(new SecurityFinding { Severity = "ERROR", Code = "EOF_OVERLAY_PE", Message = "Embedded PE executable in " + label });
                    return;
                }
            }
            string ascii = Encoding.GetEncoding("iso-8859-1").GetString(buf);
            if (ScriptMarkersRegex.IsMatch(ascii)) {
                findings.Add(new SecurityFinding { Severity = "ERROR", Code = "EOF_OVERLAY_SCRIPT", Message = "Script/code payload detected in " + label });
            }
        }

        static void CheckSpecialTokens(
            List<string> tokens,
            List<long> tokenTypes,
            List<Tuple<long?, string>> addedTokens,
            Dictionary<string, long> kvInts,
            List<SecurityFinding> findings)
        {
            if (tokens != null) {
                if (tokens.Count > ThinkOpenTokenId) {
                    string t248 = tokens[ThinkOpenTokenId];
                    if (t248 != CanonicalThinkOpen) {
                        if (KnownSpecialTokens.Contains(t248) ||
                            t248.Contains(CanonicalThinkOpen) ||
                            t248.Contains(CanonicalThinkClose) ||
                            t248.Contains("<|") ||
                            t248.IndexOf('\0') >= 0 ||
                            t248.Any(c => BidiErrorChars.Contains(c))) {
                            findings.Add(new SecurityFinding {
                                Severity = "ERROR",
                                Code = "TOKEN_248068_COLLISION",
                                Message = "Reserved token ID " + ThinkOpenTokenId + " contains spoofed/colliding token '" + t248 + "' (expected '<think>')"
                            });
                        }
                    } else if (tokenTypes != null && tokenTypes.Count > ThinkOpenTokenId &&
                               tokenTypes[ThinkOpenTokenId] != 3 && tokenTypes[ThinkOpenTokenId] != 4) {
                        findings.Add(new SecurityFinding {
                            Severity = "WARN",
                            Code = "TOKEN_248068_TYPE",
                            Message = "Token ID " + ThinkOpenTokenId + " ('<think>') has non-control token type " + tokenTypes[ThinkOpenTokenId]
                        });
                    }
                }
                var positions = new Dictionary<string, List<int>>(StringComparer.Ordinal);
                for (int i = 0; i < tokens.Count; i++) {
                    string tok = tokens[i];
                    if (KnownSpecialTokens.Contains(tok)) {
                        if (!positions.TryGetValue(tok, out var list)) {
                            list = new List<int>();
                            positions[tok] = list;
                        }
                        list.Add(i);
                    }
                }
                foreach (var kv in positions) {
                    if (kv.Value.Count > 1) {
                        string code = (kv.Value.Contains(ThinkOpenTokenId) || kv.Key == CanonicalThinkOpen)
                            ? "TOKEN_248068_COLLISION"
                            : "SPECIAL_TOKEN_COLLISION";
                        findings.Add(new SecurityFinding {
                            Severity = "ERROR",
                            Code = code,
                            Message = "Duplicate special token '" + kv.Key + "' mapped to multiple IDs: " + string.Join(", ", kv.Value.Take(8))
                        });
                    } else if (kv.Key == CanonicalThinkOpen && tokens.Count > ThinkOpenTokenId && kv.Value[0] != ThinkOpenTokenId) {
                        findings.Add(new SecurityFinding {
                            Severity = "ERROR",
                            Code = "TOKEN_248068_COLLISION",
                            Message = "'<think>' appears at unexpected token ID " + kv.Value[0] + " instead of " + ThinkOpenTokenId
                        });
                    }
                }
            }

            string[] roleKeys = {
                "tokenizer.ggml.bos_token_id",
                "tokenizer.ggml.eos_token_id",
                "tokenizer.ggml.eot_token_id",
                "tokenizer.ggml.padding_token_id"
            };
            foreach (string roleKey in roleKeys) {
                if (kvInts.TryGetValue(roleKey, out long val) && val == ThinkOpenTokenId) {
                    findings.Add(new SecurityFinding {
                        Severity = "ERROR",
                        Code = "TOKEN_248068_COLLISION",
                        Message = roleKey + " collides with reserved <think> token ID " + ThinkOpenTokenId
                    });
                }
            }

            foreach (var item in addedTokens) {
                if (item.Item1 == ThinkOpenTokenId && item.Item2 != CanonicalThinkOpen) {
                    findings.Add(new SecurityFinding {
                        Severity = "ERROR",
                        Code = "TOKEN_248068_COLLISION",
                        Message = "added_tokens entry remaps reserved ID " + ThinkOpenTokenId + " to '" + item.Item2 + "'"
                    });
                } else if (item.Item1.HasValue && item.Item1.Value != ThinkOpenTokenId && item.Item2 == CanonicalThinkOpen) {
                    findings.Add(new SecurityFinding {
                        Severity = "ERROR",
                        Code = "TOKEN_248068_COLLISION",
                        Message = "added_tokens duplicates '<think>' at token ID " + item.Item1.Value
                    });
                }
            }
        }

        static long AlignUp(long value, int alignment) => ((value + alignment - 1) / alignment) * alignment;
        static bool IsPowerOfTwo(long value) => value > 0 && (value & (value - 1)) == 0;

        sealed class TensorEntry
        {
            internal string Name;
            internal ulong Offset;
            internal ulong ByteLength;
            internal int DeclIndex;
        }

        public PreflightReport ScanGgufFile(string path, bool strict = false, PreflightLimits limits = null)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) {
                return new PreflightReport {
                    Path = path ?? "",
                    Ok = false,
                    Strict = strict,
                    Findings = new[] { new SecurityFinding { Severity = "ERROR", Code = "FILE_NOT_FOUND", Message = "GGUF file not found: " + (path ?? "") } }
                };
            }
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
                return ScanGgufStream(fs, fs.Length, path, strict, limits);
            }
        }

        public PreflightReport ScanGgufBytes(byte[] data, bool strict = false, PreflightLimits limits = null, string name = "<memory>")
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            using (var ms = new MemoryStream(data, writable: false)) {
                return ScanGgufStream(ms, data.LongLength, name, strict, limits);
            }
        }

        internal PreflightReport ScanGgufStream(Stream stream, long fileSize, string name = "<stream>", bool strict = false, PreflightLimits limits = null)
        {
            var lim = limits ?? new PreflightLimits();
            var findings = new List<SecurityFinding>();
            var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            int? version = null;
            long? kvCountOut = null;
            long? tensorCountOut = null;
            int alignment = 32;
            long? dataOffset = null;
            long? expectedDataEnd = null;
            long pos = stream.Position;

            PreflightReport Finish()
            {
                bool hasErr = findings.Any(f => f.Severity == "ERROR");
                bool hasWarn = findings.Any(f => f.Severity == "WARN");
                return new PreflightReport {
                    Path = name,
                    Ok = !hasErr && !(strict && hasWarn),
                    Strict = strict,
                    Version = version,
                    KvCount = kvCountOut,
                    TensorCount = tensorCountOut,
                    Alignment = alignment,
                    DataOffset = dataOffset,
                    ExpectedDataEnd = expectedDataEnd,
                    FileSize = fileSize,
                    Findings = findings.ToArray()
                };
            }

            long Remaining() => fileSize > pos ? fileSize - pos : 0;

            byte[] ReadBytes(int n, string label)
            {
                if (n < 0 || n > Remaining())
                    throw new InvalidDataException("TRUNCATED_GGUF:Truncated GGUF reading " + label);
                var buf = new byte[n];
                int read = 0;
                while (read < n) {
                    int got = stream.Read(buf, read, n - read);
                    if (got <= 0) throw new InvalidDataException("TRUNCATED_GGUF:Unexpected EOF reading " + label);
                    read += got;
                }
                pos += n;
                return buf;
            }

            void SkipBytes(long n, string label)
            {
                if (n < 0 || n > Remaining())
                    throw new InvalidDataException("TRUNCATED_GGUF:Truncated GGUF skipping " + label);
                stream.Seek(n, SeekOrigin.Current);
                pos += n;
            }

            uint ReadU32(string label) => BitConverter.ToUInt32(ReadBytes(4, label), 0);
            ulong ReadU64(string label) => BitConverter.ToUInt64(ReadBytes(8, label), 0);

            string ReadStr(string label, long maxLen)
            {
                ulong len = ReadU64(label + ".len");
                if (len > (ulong)maxLen) throw new InvalidDataException("STRING_TOO_LARGE:" + label);
                if (len > (ulong)Remaining() || len > int.MaxValue) throw new InvalidDataException("STRING_OOB:" + label);
                byte[] raw = ReadBytes((int)len, label);
                try { return strictUtf8.GetString(raw); }
                catch (DecoderFallbackException ex) {
                    findings.Add(new SecurityFinding { Severity = "ERROR", Code = "INVALID_UTF8", Message = "Invalid UTF-8 in " + label + ": " + ex.Message });
                    return Encoding.UTF8.GetString(raw);
                }
            }

            if (fileSize < 24) {
                findings.Add(new SecurityFinding { Severity = "ERROR", Code = "TRUNCATED_HEADER", Message = "File too small for GGUF header (" + fileSize + " < 24 bytes)" });
                return Finish();
            }

            try {
                byte[] magic = ReadBytes(4, "magic");
                if (!StartsWithBytes(magic, 0, GgufMagic)) {
                    findings.Add(new SecurityFinding { Severity = "ERROR", Code = "BAD_MAGIC", Message = "Invalid GGUF magic (expected 'GGUF')" });
                    return Finish();
                }

                uint ver = ReadU32("version");
                if (ver != 2 && ver != 3) {
                    findings.Add(new SecurityFinding { Severity = "ERROR", Code = "BAD_VERSION", Message = "Unsupported GGUF version " + ver + " (expected 2 or 3)" });
                    return Finish();
                }
                version = (int)ver;

                ulong tensorCount = ReadU64("tensor_count");
                ulong kvCount = ReadU64("kv_count");
                tensorCountOut = tensorCount > long.MaxValue ? long.MaxValue : (long)tensorCount;
                kvCountOut = kvCount > long.MaxValue ? long.MaxValue : (long)kvCount;

                if (tensorCount > (ulong)lim.MaxTensorCount) {
                    findings.Add(new SecurityFinding { Severity = "ERROR", Code = "TENSOR_COUNT_BOMB", Message = "tensor_count (" + tensorCount + ") exceeds limit" });
                    return Finish();
                }
                if (kvCount > (ulong)lim.MaxKvCount) {
                    findings.Add(new SecurityFinding { Severity = "ERROR", Code = "KV_COUNT_BOMB", Message = "kv_count (" + kvCount + ") exceeds limit" });
                    return Finish();
                }
                if (kvCount * 13UL > (ulong)Remaining()) {
                    findings.Add(new SecurityFinding { Severity = "ERROR", Code = "KV_COUNT_BOMB", Message = "kv_count (" + kvCount + ") impossible for remaining " + Remaining() + " bytes" });
                    return Finish();
                }
                if (tensorCount * 24UL > (ulong)Remaining()) {
                    findings.Add(new SecurityFinding { Severity = "ERROR", Code = "TENSOR_COUNT_BOMB", Message = "tensor_count (" + tensorCount + ") impossible for remaining " + Remaining() + " bytes" });
                    return Finish();
                }

                var seenKeys = new HashSet<string>(StringComparer.Ordinal);
                var chatTemplates = new Dictionary<string, string>(StringComparer.Ordinal);
                var kvInts = new Dictionary<string, long>(StringComparer.Ordinal);
                List<string> vocabTokens = null;
                List<long> vocabTokenTypes = null;
                var addedTokens = new List<Tuple<long?, string>>();
                bool alignmentSeen = false;

                object ReadScalar(uint vtype, string label)
                {
                    switch (vtype) {
                        case GgufTypeUint8: return (long)ReadBytes(1, label)[0];
                        case GgufTypeInt8: return (long)(sbyte)ReadBytes(1, label)[0];
                        case GgufTypeUint16: return (long)BitConverter.ToUInt16(ReadBytes(2, label), 0);
                        case GgufTypeInt16: return (long)BitConverter.ToInt16(ReadBytes(2, label), 0);
                        case GgufTypeUint32: return (long)BitConverter.ToUInt32(ReadBytes(4, label), 0);
                        case GgufTypeInt32: return (long)BitConverter.ToInt32(ReadBytes(4, label), 0);
                        case GgufTypeFloat32: return (double)BitConverter.ToSingle(ReadBytes(4, label), 0);
                        case GgufTypeBool: return ReadBytes(1, label)[0] != 0;
                        case GgufTypeUint64: {
                            ulong u = BitConverter.ToUInt64(ReadBytes(8, label), 0);
                            return u <= long.MaxValue ? (object)(long)u : (object)u;
                        }
                        case GgufTypeInt64: return BitConverter.ToInt64(ReadBytes(8, label), 0);
                        case GgufTypeFloat64: return BitConverter.ToDouble(ReadBytes(8, label), 0);
                        default: throw new InvalidDataException("BAD_KV_TYPE:" + label);
                    }
                }

                object ReadValue(string key, uint vtype, int depth)
                {
                    if (depth > lim.MaxArrayDepth) throw new InvalidDataException("ARRAY_DEPTH_BOMB:" + key);
                    if (ScalarSizes.ContainsKey(vtype)) return ReadScalar(vtype, "kv[" + key + "]");
                    if (vtype == GgufTypeString) {
                        long maxS = key.StartsWith("tokenizer.chat_template", StringComparison.Ordinal) ? lim.MaxTemplateBytes * 4L : lim.MaxStringBytes;
                        ulong len = ReadU64("kv[" + key + "].len");
                        if (len > (ulong)lim.MaxStringBytes) throw new InvalidDataException("STRING_TOO_LARGE:" + key);
                        if (len > (ulong)Remaining() || len > int.MaxValue) throw new InvalidDataException("STRING_OOB:" + key);
                        byte[] raw = ReadBytes((int)len, "kv[" + key + "]");
                        string val;
                        try { val = strictUtf8.GetString(raw); }
                        catch (DecoderFallbackException ex) {
                            findings.Add(new SecurityFinding { Severity = "ERROR", Code = "INVALID_UTF8", Message = "Invalid UTF-8 in metadata '" + key + "': " + ex.Message });
                            val = Encoding.UTF8.GetString(raw);
                        }
                        if (key.StartsWith("tokenizer.chat_template", StringComparison.Ordinal)) {
                            chatTemplates[key] = val;
                            if ((long)len > maxS)
                                findings.Add(new SecurityFinding { Severity = "ERROR", Code = "JINJA_TEMPLATE_TOO_LARGE", Message = key + " exceeds max template size" });
                        } else {
                            ScanTextHygiene(val, "metadata[" + key + "]", findings, isTemplate: false, isPathKey: PathKeyRegex.IsMatch(key));
                        }
                        return val;
                    }
                    if (vtype == GgufTypeArray) {
                        uint atype = ReadU32("kv[" + key + "].array_type");
                        ulong count = ReadU64("kv[" + key + "].array_len");
                        if (count > (ulong)lim.MaxArrayCount) throw new InvalidDataException("ARRAY_COUNT_BOMB:" + key);
                        if (ScalarSizes.TryGetValue(atype, out int elemSize)) {
                            if (count > 0 && count > (ulong)Remaining() / (ulong)elemSize)
                                throw new InvalidDataException("ARRAY_OOB:" + key);
                            if (key == "tokenizer.ggml.token_type" && count <= (ulong)lim.MaxStoredVocabTokens &&
                                (atype == GgufTypeUint8 || atype == GgufTypeInt8 || atype == GgufTypeUint16 || atype == GgufTypeInt16 ||
                                 atype == GgufTypeUint32 || atype == GgufTypeInt32 || atype == GgufTypeUint64 || atype == GgufTypeInt64)) {
                                var list = new List<long>((int)count);
                                for (ulong idx = 0; idx < count; idx++) {
                                    object sv = ReadScalar(atype, "kv[" + key + "]");
                                    list.Add(sv is long lv ? lv : (sv is ulong uv && uv <= long.MaxValue ? (long)uv : 0));
                                }
                                return list;
                            }
                            SkipBytes((long)(count * (ulong)elemSize), "kv[" + key + "]");
                            return null;
                        }
                        if (atype == GgufTypeString) {
                            if (count * 8UL > (ulong)Remaining()) throw new InvalidDataException("ARRAY_OOB:" + key);
                            bool isVocab = key == "tokenizer.ggml.tokens";
                            bool isMerges = key == "tokenizer.ggml.merges";
                            bool isVocabOrMerges = isVocab || isMerges;
                            bool isAdded = key == "tokenizer.ggml.added_tokens" || key == "tokenizer.ggml.special_tokens";
                            bool collect = (isVocab || isAdded) && count <= (ulong)lim.MaxStoredVocabTokens;
                            bool isPathK = PathKeyRegex.IsMatch(key);
                            var items = collect ? new List<string>((int)Math.Min(count, 4096UL)) : null;
                            for (ulong idx = 0; idx < count; idx++) {
                                ulong slen = ReadU64("kv[" + key + "][" + idx + "].len");
                                if (slen > (ulong)lim.MaxStringBytes) throw new InvalidDataException("STRING_TOO_LARGE:" + key);
                                if (slen > (ulong)Remaining() || slen > int.MaxValue) throw new InvalidDataException("STRING_OOB:" + key);
                                if (isVocab && slen > (ulong)lim.MaxTokenStrBytes)
                                    findings.Add(new SecurityFinding { Severity = "ERROR", Code = "OVERLONG_TOKEN", Message = "Token ID " + idx + " exceeds max length" });
                                if (collect || isAdded || slen <= (ulong)lim.MaxTokenStrBytes) {
                                    byte[] raw = ReadBytes((int)slen, "kv[" + key + "][" + idx + "]");
                                    if (Array.IndexOf(raw, (byte)0) >= 0)
                                        findings.Add(new SecurityFinding { Severity = "ERROR", Code = "NULL_BYTE_IN_METADATA", Message = "NUL byte detected in " + key + "[" + idx + "]" });
                                    string sval;
                                    try { sval = strictUtf8.GetString(raw); }
                                    catch (DecoderFallbackException) {
                                        if (!isVocabOrMerges) findings.Add(new SecurityFinding { Severity = "ERROR", Code = "INVALID_UTF8", Message = "Invalid UTF-8 in " + key + "[" + idx + "]" });
                                        sval = Encoding.UTF8.GetString(raw);
                                    }
                                    // BPE vocab/merges legitimately contain RTL/bidi codepoints and "../" merge sequences;
                                    // only scan non-vocab metadata strings and chat_template for bidi/path-traversal.
                                    if (!isVocabOrMerges) ScanTextHygiene(sval, "metadata[" + key + "[" + idx + "]]", findings, isTemplate: false, isPathKey: isPathK);
                                    if (isAdded) {
                                        string trimmed = sval.Trim();
                                        if (trimmed.StartsWith("{", StringComparison.Ordinal)) {
                                            try {
                                                var parsed = Json.Read(trimmed) as IDictionary<string, object>;
                                                if (parsed != null && Json.Get(parsed, "content") is string content) {
                                                    object idObj = Json.Get(parsed, "id");
                                                    long? tid = idObj is int ii ? (long?)ii : (idObj is long ll ? (long?)ll : null);
                                                    addedTokens.Add(Tuple.Create(tid, content));
                                                }
                                            } catch { addedTokens.Add(Tuple.Create<long?, string>(null, sval)); }
                                        } else {
                                            addedTokens.Add(Tuple.Create<long?, string>(null, sval));
                                        }
                                    }
                                    if (collect) items.Add(sval);
                                } else {
                                    SkipBytes((long)slen, "kv[" + key + "][" + idx + "]");
                                }
                            }
                            return items;
                        }
                        if (atype == GgufTypeArray) {
                            if (count * 12UL > (ulong)Remaining()) throw new InvalidDataException("ARRAY_OOB:" + key);
                            for (ulong idx = 0; idx < count; idx++) ReadValue(key + "[" + idx + "]", GgufTypeArray, depth + 1);
                            return null;
                        }
                        throw new InvalidDataException("BAD_ARRAY_TYPE:" + key);
                    }
                    throw new InvalidDataException("BAD_KV_TYPE:" + key);
                }

                for (ulong idx = 0; idx < kvCount; idx++) {
                    string key = ReadStr("kv_key[" + idx + "]", lim.MaxKeyBytes);
                    ScanTextHygiene(key, "kv_key[" + idx + "]", findings, isTemplate: false, isPathKey: false);
                    if (!seenKeys.Add(key))
                        findings.Add(new SecurityFinding { Severity = "ERROR", Code = "DUPLICATE_KV_KEY", Message = "Duplicate GGUF metadata key: '" + key + "'" });
                    uint vtype = ReadU32("kv_type[" + key + "]");
                    object val = ReadValue(key, vtype, 0);
                    if (key == "general.alignment") {
                        alignmentSeen = true;
                        bool isUint = vtype == GgufTypeUint8 || vtype == GgufTypeUint16 || vtype == GgufTypeUint32 || vtype == GgufTypeUint64;
                        long av = val is long lv ? lv : -1;
                        if (!isUint || !IsPowerOfTwo(av) || av > lim.MaxAlignment)
                            findings.Add(new SecurityFinding { Severity = "ERROR", Code = "BAD_ALIGNMENT", Message = "Invalid general.alignment=" + val });
                        else
                            alignment = (int)av;
                    } else if (val is long lv && (vtype == GgufTypeUint8 || vtype == GgufTypeInt8 || vtype == GgufTypeUint16 || vtype == GgufTypeInt16 ||
                                                  vtype == GgufTypeUint32 || vtype == GgufTypeInt32 || vtype == GgufTypeUint64 || vtype == GgufTypeInt64)) {
                        kvInts[key] = lv;
                    } else if (key == "tokenizer.ggml.tokens" && val is List<string> tokList) {
                        vocabTokens = tokList;
                    } else if (key == "tokenizer.ggml.token_type" && val is List<long> ttList) {
                        vocabTokenTypes = ttList;
                    }
                }

                var seenTensors = new HashSet<string>(StringComparer.Ordinal);
                var tensors = new List<TensorEntry>();
                ulong prevDeclOffset = 0;
                bool hasPrevDeclOffset = false;

                for (ulong idx = 0; idx < tensorCount; idx++) {
                    string tname = ReadStr("tensor_name[" + idx + "]", lim.MaxTensorNameBytes);
                    ScanTextHygiene(tname, "tensor_name[" + idx + "]", findings, isTemplate: false, isPathKey: true);
                    if (!seenTensors.Add(tname))
                        findings.Add(new SecurityFinding { Severity = "ERROR", Code = "DUPLICATE_TENSOR_NAME", Message = "Duplicate tensor name: '" + tname + "'" });
                    uint nDims = ReadU32("tensor[" + tname + "].n_dims");
                    if (nDims == 0) {
                        findings.Add(new SecurityFinding { Severity = "ERROR", Code = "TENSOR_DIMS_ZERO", Message = "Tensor '" + tname + "' has 0 dimensions" });
                        return Finish();
                    }
                    if (nDims > (uint)lim.MaxDims) {
                        findings.Add(new SecurityFinding { Severity = "ERROR", Code = "TENSOR_DIMS_TOO_HIGH", Message = "Tensor '" + tname + "' has n_dims=" + nDims + " > " + lim.MaxDims });
                        return Finish();
                    }
                    var dims = new ulong[nDims];
                    ulong prod = 1;
                    bool overflow = false;
                    for (uint d = 0; d < nDims; d++) {
                        ulong ne = ReadU64("tensor[" + tname + "].ne[" + d + "]");
                        dims[d] = ne;
                        if (ne == 0) overflow = true;
                        else if (prod > (ulong)lim.MaxTensorElements / ne) overflow = true;
                        else prod *= ne;
                    }
                    uint ttype = ReadU32("tensor[" + tname + "].type");
                    ulong toffset = ReadU64("tensor[" + tname + "].offset");
                    if (overflow) {
                        findings.Add(new SecurityFinding { Severity = "ERROR", Code = "TENSOR_DIM_OVERFLOW", Message = "Tensor '" + tname + "' dimension product overflows bounds" });
                        continue;
                    }
                    if (!GgmlTypes.TryGetValue(ttype, out var spec)) {
                        findings.Add(new SecurityFinding { Severity = "ERROR", Code = "INVALID_GGML_TYPE", Message = "Tensor '" + tname + "' uses invalid or runtime-only GGML type ID " + ttype });
                        continue;
                    }
                    if (dims[0] % (ulong)spec.BlockElems != 0) {
                        findings.Add(new SecurityFinding { Severity = "ERROR", Code = "TENSOR_BLOCK_MISALIGNED", Message = "Tensor '" + tname + "' ne[0]=" + dims[0] + " not divisible by " + spec.Name + " block size " + spec.BlockElems });
                        continue;
                    }
                    ulong nbytes = dims[0] / (ulong)spec.BlockElems;
                    bool byteOverflow = false;
                    if (nbytes > ulong.MaxValue / (ulong)spec.BlockBytes) byteOverflow = true;
                    else nbytes *= (ulong)spec.BlockBytes;
                    for (int d = 1; d < dims.Length && !byteOverflow; d++) {
                        if (nbytes > ulong.MaxValue / dims[d]) byteOverflow = true;
                        else nbytes *= dims[d];
                    }
                    if (byteOverflow) {
                        findings.Add(new SecurityFinding { Severity = "ERROR", Code = "TENSOR_DIM_OVERFLOW", Message = "Tensor '" + tname + "' byte size overflows uint64" });
                        continue;
                    }
                    if (toffset % (ulong)alignment != 0)
                        findings.Add(new SecurityFinding { Severity = "ERROR", Code = "TENSOR_OFFSET_MISALIGNED", Message = "Tensor '" + tname + "' offset " + toffset + " is not aligned to " + alignment });
                    if (hasPrevDeclOffset && toffset < prevDeclOffset)
                        findings.Add(new SecurityFinding { Severity = "ERROR", Code = "TENSOR_OFFSET_NON_MONOTONIC", Message = "Tensor '" + tname + "' offset " + toffset + " precedes previous offset " + prevDeclOffset });
                    prevDeclOffset = toffset;
                    hasPrevDeclOffset = true;
                    tensors.Add(new TensorEntry { Name = tname, Offset = toffset, ByteLength = nbytes, DeclIndex = (int)idx });
                }

                long headerEnd = stream.Position;
                long alignOff = AlignUp(headerEnd, alignment);
                dataOffset = alignOff;

                if (alignOff <= fileSize && alignOff > headerEnd) {
                    int padLen = (int)(alignOff - headerEnd);
                    byte[] pad = ReadBytes(padLen, "header_padding");
                    if (pad.Any(b => b != 0)) {
                        int before = findings.Count;
                        CheckPolyglotBytes(pad, findings, "HEADER_PADDING", "header alignment padding");
                        if (findings.Count == before)
                            findings.Add(new SecurityFinding { Severity = "WARN", Code = "NONZERO_HEADER_PADDING", Message = "Non-zero bytes in header alignment padding (" + padLen + " bytes)" });
                    }
                }

                if (tensorCount == 0) {
                    if (fileSize == headerEnd) expectedDataEnd = headerEnd;
                    else if (headerEnd <= fileSize && fileSize < alignOff) {
                        stream.Seek(headerEnd, SeekOrigin.Begin);
                        pos = headerEnd;
                        byte[] tail = ReadBytes((int)(fileSize - headerEnd), "metadata_pad");
                        expectedDataEnd = tail.All(b => b == 0) ? fileSize : headerEnd;
                    } else {
                        expectedDataEnd = alignmentSeen || fileSize >= alignOff ? alignOff : headerEnd;
                        if (fileSize == alignOff) {
                            stream.Seek(headerEnd, SeekOrigin.Begin);
                            pos = headerEnd;
                            byte[] pad = ReadBytes((int)(alignOff - headerEnd), "metadata_pad");
                            expectedDataEnd = pad.All(b => b == 0) ? alignOff : headerEnd;
                        }
                    }
                } else if (alignOff > fileSize) {
                    findings.Add(new SecurityFinding { Severity = "ERROR", Code = "TRUNCATED_DATA_SECTION", Message = "Aligned tensor data offset " + alignOff + " exceeds file size " + fileSize });
                    expectedDataEnd = alignOff;
                } else {
                    ulong maxEnd = (ulong)alignOff;
                    var sorted = tensors.OrderBy(t => t.Offset).ThenBy(t => t.DeclIndex).ToList();
                    ulong prevEndRel = 0;
                    string prevName = "";
                    foreach (var t in sorted) {
                        if (t.Offset > ulong.MaxValue - t.ByteLength || (ulong)alignOff > ulong.MaxValue - (t.Offset + t.ByteLength)) {
                            findings.Add(new SecurityFinding { Severity = "ERROR", Code = "TENSOR_OUT_OF_BOUNDS", Message = "Tensor '" + t.Name + "' overflows file offset bounds" });
                            continue;
                        }
                        ulong endRel = t.Offset + t.ByteLength;
                        ulong absEnd = (ulong)alignOff + endRel;
                        if (absEnd > (ulong)fileSize)
                            findings.Add(new SecurityFinding { Severity = "ERROR", Code = "TENSOR_OUT_OF_BOUNDS", Message = "Tensor '" + t.Name + "' exceeds file size " + fileSize });
                        if (t.Offset < prevEndRel)
                            findings.Add(new SecurityFinding { Severity = "ERROR", Code = "TENSOR_OVERLAP", Message = "Tensor '" + t.Name + "' overlaps previous tensor '" + prevName + "'" });
                        else if (t.Offset > prevEndRel && (t.Offset - prevEndRel) >= (ulong)alignment && (ulong)alignOff + t.Offset <= (ulong)fileSize) {
                            ulong gapLen = t.Offset - prevEndRel;
                            stream.Seek(alignOff + (long)prevEndRel, SeekOrigin.Begin);
                            pos = alignOff + (long)prevEndRel;
                            int sampleLen = (int)Math.Min(gapLen, (ulong)lim.MaxOverlayProbeBytes);
                            byte[] gapSample = ReadBytes(sampleLen, "inter_tensor_gap");
                            if (gapSample.Any(b => b != 0)) {
                                int before = findings.Count;
                                CheckPolyglotBytes(gapSample, findings, "INTER_TENSOR_GAP", "gap before '" + t.Name + "'");
                                if (findings.Count == before)
                                    findings.Add(new SecurityFinding { Severity = "WARN", Code = "INTER_TENSOR_GAP_DATA", Message = "Non-zero inter-tensor gap (" + gapLen + " bytes) before '" + t.Name + "'" });
                            }
                        }
                        if (endRel > prevEndRel) { prevEndRel = endRel; prevName = t.Name; }
                        if (absEnd > maxEnd) maxEnd = absEnd;
                    }
                    expectedDataEnd = maxEnd > long.MaxValue ? long.MaxValue : (long)maxEnd;
                }

                // EOF overlay / polyglot trailing-bytes check
                if (expectedDataEnd.HasValue && fileSize > expectedDataEnd.Value) {
                    long trailingLen = fileSize - expectedDataEnd.Value;
                    stream.Seek(expectedDataEnd.Value, SeekOrigin.Begin);
                    pos = expectedDataEnd.Value;
                    int sampleLen = (int)Math.Min(trailingLen, lim.MaxOverlayProbeBytes);
                    byte[] sample = ReadBytes(sampleLen, "eof_overlay");
                    int beforeCount = findings.Count;
                    CheckPolyglotBytes(sample, findings, "EOF_OVERLAY", "EOF overlay (" + trailingLen + " bytes)");
                    bool isCleanPad = trailingLen < alignment && sample.All(b => b == 0);
                    if (!isCleanPad && findings.Count == beforeCount) {
                        findings.Add(new SecurityFinding {
                            Severity = "ERROR",
                            Code = "EOF_OVERLAY_TRAILING_DATA",
                            Message = "Unexpected trailing overlay of " + trailingLen + " bytes past expected data end " + expectedDataEnd.Value
                        });
                    }
                }

                foreach (var kv in chatTemplates)
                    findings.AddRange(AnalyzeJinjaTemplate(kv.Value, kv.Key, lim));

                CheckSpecialTokens(vocabTokens, vocabTokenTypes, addedTokens, kvInts, findings);
            } catch (InvalidDataException ex) {
                string msg = ex.Message ?? "Malformed GGUF";
                int colon = msg.IndexOf(':');
                string code = (colon > 0 && msg.Substring(0, colon).All(c => (c >= 'A' && c <= 'Z') || c == '_'))
                    ? msg.Substring(0, colon)
                    : "MALFORMED_GGUF";
                findings.Add(new SecurityFinding { Severity = "ERROR", Code = code, Message = msg });
            }

            return Finish();
        }
    }
}
