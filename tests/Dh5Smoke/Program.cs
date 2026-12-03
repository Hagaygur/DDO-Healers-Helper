using System;
using System.Collections.Generic;
using System.Formats.Asn1;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

internal static class Program
{
    private const string ExpectedPluginId = "54b48548-05ff-48cf-bce1-c6270e3d4a3f";
    private const string ExpectedPluginName = "Healers Helper";
    private const string ExpectedAuthor = "Warned";
    private const string ExpectedAssemblyName = "VoK.HealersHelper";
    private const string ExpectedUpdateSourceUrl = "https://github.com/Hagaygur/DDO-Healers-Helper/releases/latest/download/plugin.metadata";
    private const uint LifeStatePropertyId = 0x10000E0Cu;
    private const uint SoulStonePropertyId = 0x10001868u;
    private const uint IncapacitatedBonusPropertyId = 0x10008250u;
    private const uint PositiveDamageVulnerabilityPropertyId = 0x10000B60u;
    private const uint NegativeDamageVulnerabilityPropertyId = 0x10000B5Cu;
    private const uint RepairDamageVulnerabilityPropertyId = 0x10001CDEu;
    private const uint HealingAmplificationPositivePropertyId = 0x10009A46u;
    private const uint HealingAmplificationNegativePropertyId = 0x10009A47u;
    private const uint HealingAmplificationRepairPropertyId = 0x10009A45u;
    private const uint CreatureGenusPropertyId = 0x10000ABCu;
    private const uint NegativeNoReductionPropertyId = 0x1000BB5Cu;
    private const uint DeathIsResurrectWardedPropertyId = 0x1000CD04u;

    // Official DH 5 Issuer public keys (DungeonHelper.Common.Trust.IssuerKeys.All) for standalone verification.
    private static readonly string[] Dh5IssuerPublicKeyPems =
    [
        """
        -----BEGIN PUBLIC KEY-----
        MIICIjANBgkqhkiG9w0BAQEFAAOCAg8AMIICCgKCAgEA/NSKszqyT4VuQ2Wqdv7m
        a/3uzuiWAksb4a4YdGpGY51ERz/nLq6/d9OkPSWgd/EFtuAbrthlTMacX4LvBgW1
        tjMgUnzoa/rV1kz1uYF/vUXGwmaQIdlcGwJ3etM509/0y0PrMYmy4bN6OGo2sFdl
        ERtzKOKIun3c9duqYfSyTCeWZycKPLNbHsMO2eCPc50Gt2clN7h4Tl8kseT9I0cw
        7nNJBtAPOKhAG9CeiPCM6nDaK/h3CVhTy/ATZpScwbI1B8PoU5NwTs2rciM/AHSI
        x98US3nO0A5/rFValMn1WAYEme0PGe9UGY06B1fc9H36c4BmSIvGhmbURLLn2dqI
        0Iv8BpKpqo0rARi2x+8JbIgp46DutuL7GBfluLTGRmAAT+qujlLSgmb2BS95iaxU
        /E6JGpIBtxFsLAJBq1EEuVECz6s6pYwtU4X0Xc+0/SkOB9K959P9ggjx+oTvkzYY
        +pZct8QJ29z36TEkJo2pRNMT5KATrKU//rVvHm68rmmVztp58RcVFVJBe0MjQE85
        WimZMhzimOCpBi8Pe145n9nV3EOeC5wRzX0EE19bEYhpIBOkQnXkw8pp+NJaQmRi
        g+btOCM2BnMlJGvb4zqtqwNfBFrYp75iDNOcF9KY4qYh1OuBZ6i2sckQ4zFpdwda
        Mh0xljf1LIvwH0E14M/zXCcCAwEAAQ==
        -----END PUBLIC KEY-----
        """,
        """
        -----BEGIN PUBLIC KEY-----
        MIICIjANBgkqhkiG9w0BAQEFAAOCAg8AMIICCgKCAgEA7NRxqo5aL2dvgiA8EHO7
        ebwFWFmng3XxwkKyDqROB23bQZ8fB+MQgp83r5GRQ+wMG+BAXzfIsVnbXRbQu2xr
        Of0jph3f7VYk/bUIXqumCRgQvpKMNkzTFG8tST3kodIib0oL/RyLxbxZHULy7rLx
        NXMpKPaDprLMdPX4yab3pXVUuG6+Ku10BmJ5ZpEYpTRJdlX3cqWv113BBKh/cmqU
        KEh31Td5bJSTopnTu54I5Yblihr47DgqXCg67krz4v1DxmsZjdU7eREBNvu8u7RE
        HZ7D6FHNXUtAPwVIqUZwrk09rPggWFBjP0/kyY/OcfjEEGRCaPKPFpEit0N+4eRe
        wzXP5cJfZnQMN9JBA0QSqx8jx46MbYRgQAHHxgEYtoGWECG6+bLDPR5rYyuy8vR6
        m2E8S5h9e7NPdA8s0wpo2r4lG25aHzTD2i99gwYpBaiqzXeBMZMz3GEGn8Lfx1fZ
        l+jjKKXrbLPrPhhxi6WgIx7TpeVllReLF8aK1lVWhF+e35VB4lBnFbfTCJXjdtdE
        JQCmESR3yOuCCrckPtyutIZDpTJJEAb5X2cgazDOYiyClZR7xa9BhP1Qtr/rmPFc
        inkikyNrtgzP6hRgD9EsvNmXhrQoSsXJV9oQxhpleCVbDB6E5ZZWc/THZHTm0jjf
        XfR9M5d/QeDiu0A75hOwG/cCAwEAAQ==
        -----END PUBLIC KEY-----
        """,
        """
        -----BEGIN PUBLIC KEY-----
        MIICIjANBgkqhkiG9w0BAQEFAAOCAg8AMIICCgKCAgEArHeOe3w5hbuuW2uJUDXx
        8ks9q7GeWRqW56+C84TS8CUFrS7YkI9LUmkyl5ezb6CqWOVmZuuus+X+loKJb6z6
        EPs/19g7Kyoxhhnt0YJ5UOfBiPW9xcR0hUYs7zS3JncFqayHs67QZAvxPg7Qu3QK
        X5w8dWYXvGDYyYc7q0+QKid4AuS3ihGKpIJGBn/gpYcZR8+yLQ+iTP3gZrzeTjuM
        BrFMWCB4NazkBl6Q6b5HyhxDhJTVONfDcLfKg/Vw/Rz9x6Xh22D8rCfyvfR8jlDk
        4VcXS3U25PaYrRBkD6Ucju8LUiO32sZJSXLGhn7BMoRG34nDvrMVlUGyHfAbUQpD
        zHG4+E7tip7Bkq9bHuJvmfFJBrPx+0qrml8ZFlEOuLCuRDJIcgmXa+BznBWgyFLl
        vkJYzrmqExQcySN4ckbXHEeiv/3SpTIqGVWuG/hqhdYdYQvwPv8XY8aGzbAs/8kM
        Evq7Ey3jioSqRB+WakesXeC8TpFM5sNbQxtS3aLo7ScZhNj4Npl2UEzs7tibczmZ
        5UqSUTDH9Qx1cLvVD7LN2DuN7knibwaH42rHU/jfOfg/ZjTRFNqhxvwqDOEI0ynb
        tK1cCjiotJVzuLbIYQFn742Q7KAU96UqQ1ziFYXCpZYBxX2xOeu/6G33VU2M9216
        tnVLJz9H+7Bva0hYkDNjDMMCAwEAAQ==
        -----END PUBLIC KEY-----
        """,
        """
        -----BEGIN PUBLIC KEY-----
        MIICIjANBgkqhkiG9w0BAQEFAAOCAg8AMIICCgKCAgEAsxBADWLHQH/j38K79WFi
        3HQlyU73gF9iM433UewsK3zoRXMpsRg83n4Ts34TtTne/MobuCWpK78imw/DEZF8
        RZD8zBwe2uTg7whqBST/fX1xc8xofv4NwxXvMm4DivnNsZq1Zk3GiBGxxKjIqntk
        Fw1U1ekpFOdBBuGi+UousOqVDdObAcKdDX1srCUqXOV3uYKNx2btSbVUfXY4Yaha
        Ynnct/aEGWlLQushMfrWx5vihY/150KI36k9RV4SeTdfsfANnAOrn5k/jTUpRMNi
        zyaTCz7LyyaPbeDAOQxCEz/ZL6Csszc4nClvqOaOejKuMlSJ2xbfj0U3GKb8EcRt
        sLC4/XmHcaZ/5i7H02NvGXPribBI/bb7sYssoYpyYuk/Pp4+J8NxiRqjbUCfdGOU
        jUUnnIFQQdiOpu23X2Mp2Dy7DT8e65+tB043k2tTKwbHfHk18vCfTbN+rDjBIPEu
        YurlaAgje3CN4EJrIXt6nE+skeStkVkB7GSbYUbiyZP6hITtPfVUR3LoMLO4NUYx
        tBgvQ13bTdL2J8kMove79BOPZTii9qfzfbmoiM2y6G+QEvHgZylVjrQQ1pwehSbt
        Mw0wrVxFKUO8FFvd2xz4VrzsuRRMXTvSSNGTAHnZIhY1DeWcdXv4HpCwkvPLQoLE
        rftxfNSLLIyzuHvQ1DFmxxECAwEAAQ==
        -----END PUBLIC KEY-----
        """
    ];

    private static async Task<int> Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("Usage: Dh5Smoke <dh5-plugin-zip-or-dll> <dh5-sdk-dir> [--require-signed]");
            return 2;
        }

        string targetPath = Path.GetFullPath(args[0]);
        string sdkDir = Path.GetFullPath(args[1]);
        bool requireSigned = args.Any(a => a.Equals("--require-signed", StringComparison.OrdinalIgnoreCase));
        string sdkDllPath = Path.Combine(sdkDir, "VoK.Sdk.dll");
        if (!File.Exists(sdkDllPath))
            throw new FileNotFoundException("VoK.Sdk.dll not found in DH 5 SDK directory.", sdkDllPath);

        string tempWork = Path.Combine(Path.GetTempPath(), "hh-dh5-smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempWork);

        try
        {
            string dllPath;
            string[] assembliesToScan;
            if (targetPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                dllPath = VerifyAndExtractZip(targetPath, tempWork, requireSigned);
                assembliesToScan = Directory.GetFiles(tempWork, "*.dll", SearchOption.AllDirectories)
                    .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
            else
            {
                if (requireSigned)
                    throw new Exception("--require-signed requires a packaged DH 5 plugin .zip archive");
                dllPath = targetPath;
                assembliesToScan = [dllPath];
                Console.WriteLine($"PASS Direct DLL smoke target: {Path.GetFileName(dllPath)} (unsigned mode)");
            }

            VerifyPeReferencesAndTokens(dllPath, sdkDllPath, assembliesToScan);
            await RunFunctionalRuntimeSmokeAsync(dllPath, sdkDllPath, tempWork);
            Console.WriteLine("ALL DH 5 SMOKE CHECKS PASSED.");
            return 0;
        }
        finally
        {
            try { Directory.Delete(tempWork, true); } catch { }
        }
    }

    private static string VerifyAndExtractZip(string zipPath, string extractDir, bool requireSigned)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        var entries = archive.Entries.Select(e => e.FullName).ToList();

        foreach (string name in entries)
        {
            if (name.Contains('\\') || name.StartsWith("./", StringComparison.Ordinal) || name.StartsWith("/", StringComparison.Ordinal))
                throw new Exception($"Non-canonical archive entry path: '{name}'");
            if (name.Contains('/'))
                throw new Exception($"DH 5 plugin ZIP must place files at archive root (no folder prefix): '{name}'");
            string lower = name.ToLowerInvariant();
            if (lower is "vok.sdk.dll" || lower.EndsWith(".pdb", StringComparison.Ordinal) || lower.EndsWith(".key", StringComparison.Ordinal) || lower.EndsWith(".pfx", StringComparison.Ordinal))
                throw new Exception($"Forbidden file in DH 5 plugin ZIP: '{name}'");
        }

        foreach (var entry in archive.Entries)
        {
            string dest = Path.Combine(extractDir, entry.FullName);
            entry.ExtractToFile(dest, overwrite: true);
        }

        string metaPath = Path.Combine(extractDir, "plugin.metadata");
        if (!File.Exists(metaPath))
            throw new Exception("Missing plugin.metadata at archive root");

        using (var metaDoc = JsonDocument.Parse(File.ReadAllText(metaPath)))
        {
            var root = metaDoc.RootElement;
            string pluginName = root.GetProperty("PluginName").GetString() ?? "";
            string updateSource = root.GetProperty("UpdateSource").GetString() ?? "";
            string curVer = root.GetProperty("CurrentVersion").GetString() ?? "";
            if (pluginName != ExpectedPluginName)
                throw new Exception($"plugin.metadata PluginName mismatch: expected '{ExpectedPluginName}', got '{pluginName}'");
            if (updateSource != ExpectedUpdateSourceUrl)
                throw new Exception($"plugin.metadata UpdateSource mismatch: expected '{ExpectedUpdateSourceUrl}', got '{updateSource}'");
            if (string.IsNullOrWhiteSpace(curVer))
                throw new Exception("plugin.metadata CurrentVersion is empty");
            bool allowedHasCurrent = root.GetProperty("AllowedVersions").EnumerateArray()
                .Any(v => v.GetProperty("Version").GetString() == curVer);
            if (!allowedHasCurrent)
                throw new Exception($"plugin.metadata AllowedVersions does not include CurrentVersion '{curVer}'");
        }

        string dllPath = Path.Combine(extractDir, ExpectedAssemblyName + ".dll");
        if (!File.Exists(dllPath) || !File.Exists(Path.Combine(extractDir, ExpectedAssemblyName + ".deps.json")))
            throw new Exception("Missing VoK.HealersHelper.dll or VoK.HealersHelper.deps.json at archive root");

        string manifestPath = Path.Combine(extractDir, ExpectedPluginName + ".manifest");
        bool isSigned = File.Exists(manifestPath);
        if (requireSigned && !isSigned)
            throw new Exception("Expected signed DH 5 bundle (--require-signed), but manifest is missing");

        if (isSigned)
        {
            var expected8 = new[]
            {
                $"{ExpectedPluginName}.entitlement",
                $"{ExpectedPluginName}.entitlement.sig",
                $"{ExpectedPluginName}.manifest",
                $"{ExpectedPluginName}.manifest.sig",
                $"{ExpectedPluginName}.pem",
                $"{ExpectedAssemblyName}.deps.json",
                $"{ExpectedAssemblyName}.dll",
                "plugin.metadata"
            };
            var actualSorted = entries.OrderBy(s => s, StringComparer.Ordinal).ToArray();
            var expectedSorted = expected8.OrderBy(s => s, StringComparer.Ordinal).ToArray();
            if (!actualSorted.SequenceEqual(expectedSorted))
                throw new Exception($"Signed DH 5 ZIP entries mismatch.\nExpected: {string.Join(", ", expectedSorted)}\nActual  : {string.Join(", ", actualSorted)}");

            VerifyCryptographicTrustGate(extractDir, dllPath);
            Console.WriteLine("PASS DH 5 signed ZIP archive layout, entitlement issuer sig, SPKI fingerprint, manifest bidirectional SHA-256, and Authenticode verification");
        }
        else
        {
            Console.WriteLine("PASS DH 5 unsigned ZIP archive layout and plugin.metadata verification");
        }

        return dllPath;
    }

    private static void VerifyCryptographicTrustGate(string dir, string dllPath)
    {
        byte[] entBytes = File.ReadAllBytes(Path.Combine(dir, $"{ExpectedPluginName}.entitlement"));
        byte[] entSig = File.ReadAllBytes(Path.Combine(dir, $"{ExpectedPluginName}.entitlement.sig"));
        byte[] manifestBytes = File.ReadAllBytes(Path.Combine(dir, $"{ExpectedPluginName}.manifest"));
        byte[] manifestSig = File.ReadAllBytes(Path.Combine(dir, $"{ExpectedPluginName}.manifest.sig"));
        string pemText = File.ReadAllText(Path.Combine(dir, $"{ExpectedPluginName}.pem"));

        // 1. Verify entitlement signature against DH 5 IssuerKeys.All.
        bool issuerVerified = false;
        foreach (string issuerPem in Dh5IssuerPublicKeyPems)
        {
            using var issuerRsa = RSA.Create();
            issuerRsa.ImportFromPem(issuerPem);
            if (issuerRsa.VerifyData(entBytes, entSig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
            {
                issuerVerified = true;
                break;
            }
        }
        if (!issuerVerified)
            throw new Exception("Entitlement signature failed verification against DH 5 IssuerKeys.All");

        // 2. Parse entitlement & compare authorKeyFingerprint to .pem SPKI SHA-256.
        string expectedFp;
        using (var entDoc = JsonDocument.Parse(entBytes))
        {
            var root = entDoc.RootElement;
            if (!string.Equals(root.GetProperty("pluginId").GetString(), ExpectedPluginId, StringComparison.OrdinalIgnoreCase))
                throw new Exception("Entitlement pluginId mismatch");
            if (root.GetProperty("pluginName").GetString() != ExpectedPluginName)
                throw new Exception("Entitlement pluginName mismatch");
            if (root.GetProperty("authorName").GetString() != ExpectedAuthor)
                throw new Exception("Entitlement authorName mismatch");
            expectedFp = (root.GetProperty("authorKeyFingerprint").GetString() ?? "").Trim().ToUpperInvariant();
        }

        using var authorRsa = RSA.Create();
        authorRsa.ImportFromPem(pemText);
        string actualPemFp = Convert.ToHexString(SHA256.HashData(authorRsa.ExportSubjectPublicKeyInfo()));
        if (!string.Equals(actualPemFp, expectedFp, StringComparison.OrdinalIgnoreCase))
            throw new Exception($".pem SPKI SHA-256 '{actualPemFp}' != entitlement authorKeyFingerprint '{expectedFp}'");

        // 3. Verify manifest signature with .pem and bidirectional SHA-256 over every file.
        if (!authorRsa.VerifyData(manifestBytes, manifestSig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
            throw new Exception("Manifest RSA-SHA256 signature failed verification against author .pem");

        var manifestMap = new Dictionary<string, string>(StringComparer.Ordinal);
        using (var manDoc = JsonDocument.Parse(manifestBytes))
        {
            var root = manDoc.RootElement;
            if (root.GetProperty("formatVersion").GetInt32() != 1)
                throw new Exception("Manifest formatVersion must be 1");
            if (root.GetProperty("pluginName").GetString() != ExpectedPluginName)
                throw new Exception("Manifest pluginName mismatch");
            foreach (var item in root.GetProperty("entries").EnumerateArray())
            {
                string path = item.GetProperty("path").GetString()!;
                string sha = item.GetProperty("sha256").GetString()!.ToUpperInvariant();
                manifestMap[path] = sha;
            }
        }

        var diskFiles = Directory.GetFiles(dir)
            .Select(Path.GetFileName)
            .Where(n => n is not null && n != $"{ExpectedPluginName}.manifest" && n != $"{ExpectedPluginName}.manifest.sig")
            .Select(n => n!)
            .ToHashSet(StringComparer.Ordinal);

        if (!diskFiles.SetEquals(manifestMap.Keys))
            throw new Exception($"Manifest entry set mismatch.\nManifest: {string.Join(", ", manifestMap.Keys.Order())}\nDisk    : {string.Join(", ", diskFiles.Order())}");

        foreach (var (rel, expectedSha) in manifestMap)
        {
            string actualSha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(dir, rel))));
            if (!string.Equals(actualSha, expectedSha, StringComparison.OrdinalIgnoreCase))
                throw new Exception($"Manifest SHA-256 mismatch for '{rel}': expected {expectedSha}, got {actualSha}");
        }

        // 4. On Windows: verify Authenticode signature integrity + signer cert SPKI == authorKeyFingerprint.
        if (OperatingSystem.IsWindows())
        {
            VerifyWindowsAuthenticode(dllPath, expectedFp);
        }
    }

    private static void VerifyWindowsAuthenticode(string dllPath, string expectedSpkiFp)
    {
        byte[] pkcs7;
        using (var fs = File.OpenRead(dllPath))
        using (var pe = new PEReader(fs))
        {
            var dir = pe.PEHeaders.PEHeader?.CertificateTableDirectory ?? default;
            if (dir.RelativeVirtualAddress <= 0 || dir.Size <= 8)
                throw new Exception($"DLL '{dllPath}' does not contain a PE Authenticode certificate table");
            fs.Position = dir.RelativeVirtualAddress;
            using var br = new BinaryReader(fs, Encoding.UTF8, leaveOpen: true);
            int dwLength = br.ReadInt32();
            _ = br.ReadUInt16(); // wRevision
            ushort wCertType = br.ReadUInt16();
            if (wCertType != 0x0002 || dwLength <= 8)
                throw new Exception($"Unexpected WIN_CERTIFICATE type 0x{wCertType:X4} or length {dwLength}");
            pkcs7 = br.ReadBytes(dwLength - 8);
        }

        var root = new AsnReader(pkcs7, AsnEncodingRules.BER).ReadSequence();
        _ = root.ReadObjectIdentifier();
        var signedData = root.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 0)).ReadSequence();
        _ = signedData.ReadInteger();
        _ = signedData.ReadSetOf();
        _ = signedData.ReadSequence();
        var certsSet = signedData.ReadSetOf(new Asn1Tag(TagClass.ContextSpecific, 0));
        bool matchedSigner = false;
        while (certsSet.HasData)
        {
            ReadOnlyMemory<byte> certDer = certsSet.ReadEncodedValue();
            using X509Certificate2 cert = X509CertificateLoader.LoadCertificate(certDer.Span);
            using RSA? certRsa = cert.GetRSAPublicKey();
            if (certRsa is null) continue;
            string certFp = Convert.ToHexString(SHA256.HashData(certRsa.ExportSubjectPublicKeyInfo()));
            if (string.Equals(certFp, expectedSpkiFp, StringComparison.OrdinalIgnoreCase))
            {
                matchedSigner = true;
                break;
            }
        }
        if (!matchedSigner)
            throw new Exception($"Authenticode PKCS#7 signer cert SPKI did not match authorKeyFingerprint '{expectedSpkiFp}'");

        // Verify PE digest integrity via WinVerifyTrust (allowing self-signed untrusted root, matching DH 5's AuthenticodeVerifier).
        int trustStatus = WinVerifyTrustFile(dllPath);
        const int TrustESubjectNotTrusted = unchecked((int)0x800B0004);
        const int CertEUntrustedRoot = unchecked((int)0x800B0109);
        const int CertEChaining = unchecked((int)0x800B010A);
        if (trustStatus != 0 && trustStatus != CertEUntrustedRoot && trustStatus != CertEChaining && trustStatus != TrustESubjectNotTrusted)
            throw new Exception($"WinVerifyTrust failed on '{dllPath}' with HRESULT 0x{trustStatus:X8}");
    }

    // DH 5 PluginLoader security scanner rules (DungeonHelper.dll 5.0.858).
    private static readonly HashSet<string> ForbiddenDh5PInvokes = new(StringComparer.OrdinalIgnoreCase)
    {
        "ReadProcessMemory",
        "WriteProcessMemory",
        "OpenProcess",
        "VirtualAllocEx",
        "VirtualProtectEx",
        "CreateRemoteThread",
        "NtReadVirtualMemory",
        "NtWriteVirtualMemory",
        "SetWindowsHookExA",
        "SetWindowsHookExW",
        "LoadLibraryA",
        "LoadLibraryW",
        "LoadLibraryExA",
        "LoadLibraryExW",
        "GetProcAddress"
    };

    private static readonly HashSet<string> ForbiddenDh5TypeRefs = new(StringComparer.Ordinal)
    {
        "System.Runtime.Loader.AssemblyLoadContext",
        "System.Runtime.InteropServices.NativeLibrary",
        "System.Reflection.Emit.DynamicMethod",
        "System.Reflection.Emit.ILGenerator",
        "System.Reflection.Emit.AssemblyBuilder",
        "System.Reflection.Emit.MethodBuilder",
        "System.Reflection.Emit.TypeBuilder"
    };

    private static readonly HashSet<string> ForbiddenDh5MemberRefs = new(StringComparer.Ordinal)
    {
        "System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer",
        "System.Reflection.Assembly.Load",
        "System.Reflection.Assembly.LoadFile",
        "System.Reflection.Assembly.LoadFrom",
        "System.Reflection.Assembly.UnsafeLoadFrom"
    };

    private static void VerifyDh5SecurityConstraints(MetadataReader mr)
    {
        var violations = new List<string>();

        // Rule 1: No System.Security.UnverifiableCodeAttribute (no unsafe code).
        foreach (CustomAttributeHandle cah in mr.CustomAttributes)
        {
            CustomAttribute ca = mr.GetCustomAttribute(cah);
            string? attrTypeName = ResolveCustomAttributeTypeName(mr, ca.Constructor);
            if (string.Equals(attrTypeName, "System.Security.UnverifiableCodeAttribute", StringComparison.Ordinal))
                violations.Add("Rule 1 (UnverifiableCodeAttribute / unsafe code)");
        }

        // Rule 2: No forbidden P/Invoke (MethodImport.Name or MethodDefinition.Name, case-insensitive).
        foreach (MethodDefinitionHandle mh in mr.MethodDefinitions)
        {
            MethodDefinition md = mr.GetMethodDefinition(mh);
            MethodImport import = md.GetImport();
            bool isPInvoke = (md.Attributes & MethodAttributes.PinvokeImpl) != 0 || !import.Name.IsNil;
            if (!isPInvoke)
                continue;

            string methodName = mr.GetString(md.Name);
            string importName = import.Name.IsNil ? string.Empty : mr.GetString(import.Name);
            if (ForbiddenDh5PInvokes.Contains(methodName))
                violations.Add($"Rule 2 (forbidden P/Invoke MethodDefinition): {methodName}");
            if (!string.IsNullOrEmpty(importName) && ForbiddenDh5PInvokes.Contains(importName))
                violations.Add($"Rule 2 (forbidden P/Invoke MethodImport): {importName} (method {methodName})");
        }

        // Rule 3: No forbidden TypeReferences.
        foreach (TypeReferenceHandle trh in mr.TypeReferences)
        {
            string? fullName = GetFullTypeName(mr, trh);
            if (!string.IsNullOrEmpty(fullName) && ForbiddenDh5TypeRefs.Contains(fullName))
                violations.Add($"Rule 3 (forbidden TypeReference): {fullName}");
        }

        // Rule 4: No forbidden MemberReferences.
        foreach (MemberReferenceHandle mrh in mr.MemberReferences)
        {
            MemberReference mref = mr.GetMemberReference(mrh);
            string? parentType = GetFullTypeName(mr, mref.Parent);
            if (string.IsNullOrEmpty(parentType))
                continue;

            string memberFullName = $"{parentType}.{mr.GetString(mref.Name)}";
            if (ForbiddenDh5MemberRefs.Contains(memberFullName))
                violations.Add($"Rule 4 (forbidden MemberReference): {memberFullName}");
        }

        if (violations.Count > 0)
        {
            throw new Exception("DH 5 security constraint violation(s):\n - " + string.Join("\n - ", violations));
        }
    }

    private static string? ResolveCustomAttributeTypeName(MetadataReader mr, EntityHandle ctorHandle)
    {
        return ctorHandle.Kind switch
        {
            HandleKind.MemberReference => GetFullTypeName(mr, mr.GetMemberReference((MemberReferenceHandle)ctorHandle).Parent),
            HandleKind.MethodDefinition => GetFullTypeName(mr, mr.GetMethodDefinition((MethodDefinitionHandle)ctorHandle).GetDeclaringType()),
            _ => null
        };
    }

    private static string? GetFullTypeName(MetadataReader mr, EntityHandle handle)
    {
        if (handle.IsNil)
            return null;

        if (handle.Kind == HandleKind.TypeReference)
        {
            TypeReference tr = mr.GetTypeReference((TypeReferenceHandle)handle);
            string name = mr.GetString(tr.Name);
            if (tr.ResolutionScope.Kind == HandleKind.TypeReference)
            {
                string? declaring = GetFullTypeName(mr, tr.ResolutionScope);
                return string.IsNullOrEmpty(declaring) ? name : $"{declaring}+{name}";
            }
            string ns = mr.GetString(tr.Namespace);
            return string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
        }

        if (handle.Kind == HandleKind.TypeDefinition)
        {
            TypeDefinition td = mr.GetTypeDefinition((TypeDefinitionHandle)handle);
            string name = mr.GetString(td.Name);
            TypeDefinitionHandle declaringHandle = td.GetDeclaringType();
            if (!declaringHandle.IsNil)
            {
                string? declaring = GetFullTypeName(mr, declaringHandle);
                return string.IsNullOrEmpty(declaring) ? name : $"{declaring}+{name}";
            }
            string ns = mr.GetString(td.Namespace);
            return string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
        }

        return null;
    }

    private static void VerifyPeReferencesAndTokens(string dllPath, string sdkDllPath, string[] assembliesToScan)
    {
        var forbiddenRefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "System.Windows.Forms",
            "System.Media",
            "System.Windows.Extensions",
            "System.Drawing.Common"
        };

        var typeRefTokens = new List<int>();
        var memberRefTokens = new List<int>();

        var scannedAssemblies = new List<string>();
        foreach (string candidatePath in assembliesToScan)
        {
            using var fs = File.OpenRead(candidatePath);
            using var pe = new PEReader(fs);
            bool isMainPlugin = string.Equals(Path.GetFullPath(candidatePath), Path.GetFullPath(dllPath), StringComparison.OrdinalIgnoreCase);
            if (!pe.HasMetadata)
            {
                if (isMainPlugin)
                    throw new Exception($"Main DH 5 plugin assembly has no managed metadata: '{candidatePath}'");
                continue;
            }

            MetadataReader mr = pe.GetMetadataReader();
            try
            {
                VerifyDh5SecurityConstraints(mr);
            }
            catch (Exception ex)
            {
                throw new Exception($"Assembly '{Path.GetFileName(candidatePath)}' failed DH 5 security scan: {ex.Message}", ex);
            }
            scannedAssemblies.Add(Path.GetFileName(candidatePath));

            if (isMainPlugin)
            {
                foreach (AssemblyReferenceHandle handle in mr.AssemblyReferences)
                {
                    string refName = mr.GetString(mr.GetAssemblyReference(handle).Name);
                    if (forbiddenRefs.Contains(refName))
                        throw new Exception($"Forbidden DH 4 desktop assembly reference in DH 5 plugin: '{refName}'");
                }

                foreach (TypeReferenceHandle tr in mr.TypeReferences)
                    typeRefTokens.Add(System.Reflection.Metadata.Ecma335.MetadataTokens.GetToken(tr));

                foreach (MemberReferenceHandle mem in mr.MemberReferences)
                    memberRefTokens.Add(System.Reflection.Metadata.Ecma335.MetadataTokens.GetToken(mem));
            }
        }

        if (scannedAssemblies.Count == 0)
            throw new Exception("No managed assemblies were scanned by VerifyDh5SecurityConstraints");
        Console.WriteLine($"PASS DH 5 security constraints (no unsafe, 0/15 forbidden P/Invokes, 0/7 forbidden TypeRefs, 0/5 forbidden MemberRefs) on {scannedAssemblies.Count} assembly(ies): {string.Join(", ", scannedAssemblies)}");

        var alc = new IsolatedPluginAlc(sdkDllPath);
        try
        {
            Assembly asm = alc.LoadFromAssemblyPath(dllPath);
            Module mod = asm.ManifestModule;

            int resolvedTypes = 0;
            foreach (int token in typeRefTokens)
            {
                _ = mod.ResolveType(token) ?? throw new Exception($"Unresolved TypeRef token 0x{token:X8}");
                resolvedTypes++;
            }

            int resolvedMembers = 0;
            Type[] structArgs = [typeof(int), typeof(int), typeof(int), typeof(int)];
            Type[] refArgs = [typeof(string), typeof(string), typeof(string), typeof(string)];
            foreach (int token in memberRefTokens)
            {
                MemberInfo? resolved;
                try
                {
                    resolved = mod.ResolveMember(token);
                }
                catch (ArgumentException ex) when (ex.Message.Contains("generic context", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        resolved = mod.ResolveMember(token, structArgs, structArgs);
                    }
                    catch (ArgumentException)
                    {
                        resolved = mod.ResolveMember(token, refArgs, refArgs);
                    }
                }
                if (resolved is null)
                    throw new Exception($"Unresolved MemberRef token 0x{token:X8}");
                resolvedMembers++;
            }

            Console.WriteLine($"PASS Isolated ALC PE inspection: 0 WinForms/System.Media refs, {resolvedTypes} TypeRefs + {resolvedMembers} MemberRefs resolved (0 unresolved)");
        }
        finally
        {
            alc.Unload();
        }
    }

    private static async Task RunFunctionalRuntimeSmokeAsync(string dllPath, string sdkDllPath, string tempWork)
    {
        var alc = new IsolatedPluginAlc(sdkDllPath, isCollectible: false);
        Assembly sdk = alc.LoadFromAssemblyPath(sdkDllPath);
        Assembly pluginAsm = alc.LoadFromAssemblyPath(dllPath);

            // 1. Assembly & Plugin Attribute Identity + 36x36 PNG Icon check
            string? company = pluginAsm.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company;
            if (company != ExpectedAuthor)
                throw new Exception($"Expected [AssemblyCompany(\"{ExpectedAuthor}\")], got '{company}'");

            Type iPluginType = sdk.GetType("VoK.Sdk.IPlugin")!;
            Type pluginIdAttrType = sdk.GetType("VoK.Sdk.PluginIdAttribute")!;
            Type pluginNameAttrType = sdk.GetType("VoK.Sdk.PluginNameAttribute")!;
            Type pluginIconAttrType = sdk.GetType("VoK.Sdk.PluginIconAttribute")!;

            Type pluginType = pluginAsm.GetTypes().Single(t => t.IsPublic && !t.IsAbstract && iPluginType.IsAssignableFrom(t));

            object idAttr = pluginType.GetCustomAttribute(pluginIdAttrType) ?? throw new Exception("Missing [PluginId] attribute");
            Guid actualId = (Guid)pluginIdAttrType.GetProperty("Id")!.GetValue(idAttr)!;
            if (actualId != new Guid(ExpectedPluginId))
                throw new Exception($"PluginId mismatch: {actualId}");

            object nameAttr = pluginType.GetCustomAttribute(pluginNameAttrType) ?? throw new Exception("Missing [PluginName] attribute");
            string actualName = (string)pluginNameAttrType.GetProperty("Name")!.GetValue(nameAttr)!;
            if (actualName != ExpectedPluginName)
                throw new Exception($"PluginName mismatch: '{actualName}'");

            object iconAttr = pluginType.GetCustomAttribute(pluginIconAttrType) ?? throw new Exception("Missing [PluginIcon] attribute");
            string iconSuffix = (string)pluginIconAttrType.GetProperty("ResourceName")!.GetValue(iconAttr)!;
            string iconResName = pluginAsm.GetManifestResourceNames()
                .Single(n => n.EndsWith(iconSuffix, StringComparison.OrdinalIgnoreCase));
            using (Stream rs = pluginAsm.GetManifestResourceStream(iconResName)!)
            using (var ms = new MemoryStream())
            {
                rs.CopyTo(ms);
                byte[] png = ms.ToArray();
                if (png.Length < 24 || png[0] != 0x89 || png[1] != 0x50 || png[2] != 0x4E || png[3] != 0x47)
                    throw new Exception("Embedded Icon.png is not a valid PNG");
                int width = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
                int height = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
                if (width != 36 || height != 36)
                    throw new Exception($"Embedded Icon.png must be 36x36, got {width}x{height}");
            }

            Console.WriteLine("PASS [PluginId], [PluginName], [AssemblyCompany], and 36x36 PNG [PluginIcon(\"Icon.png\")] verified");

            // 2. Instantiate plugin & verify WindowVisible round-trip (false -> true -> false)
            object plugin = Activator.CreateInstance(pluginType)!;
            PropertyInfo windowVisibleProp = pluginType.GetProperty("WindowVisible")!;
            if ((bool)windowVisibleProp.GetValue(plugin)! != false)
                throw new Exception("WindowVisible must default to false");
            windowVisibleProp.SetValue(plugin, true);
            if ((bool)windowVisibleProp.GetValue(plugin)! != true)
                throw new Exception("WindowVisible did not accept true");
            windowVisibleProp.SetValue(plugin, false);
            if ((bool)windowVisibleProp.GetValue(plugin)! != false)
                throw new Exception("WindowVisible did not round-trip back to false");
            Console.WriteLine("PASS IPlugin.WindowVisible round-trip (false -> true -> false)");

            // 3. Wire dynamic mock DH 5 SDK providers & test async LifeState 0x10000E0C hydration,
            //    Party.OnMemberConnectionChanged, Targetless InvokeHotbar, /hh commands + 3 themes, and Dispose!
            var mock = new Dh5MockHarness(sdk);
            string pluginFolder = Path.Combine(tempWork, "plugin-data");
            Directory.CreateDirectory(pluginFolder);

            pluginType.GetMethod("Initialize")!.Invoke(plugin, new[] { mock.GameDataProxy, mock.EventProviderProxy, pluginFolder });
            object engine = pluginType.GetProperty("Engine", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(plugin)!;
            Type engineType = engine.GetType();
            bool expectedWine = OperatingSystem.IsWindows()
                && (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WINELOADERNOEXEC"))
                    || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WINEPREFIX"))
                    || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("STEAM_COMPAT_DATA_PATH"))
                    || File.Exists(@"Z:\etc\os-release"));
            bool isWineRuntime = (bool)engineType.GetField("IsWineRuntime", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(null)!;
            bool detectedWine = (bool)engineType.GetMethod("DetectWineRuntime", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!.Invoke(null, null)!;
            if (isWineRuntime != expectedWine || detectedWine != expectedWine)
                throw new Exception($"Dh5HealerEngine Wine detection mismatch: IsWineRuntime={isWineRuntime}, DetectWineRuntime()={detectedWine}, expected={expectedWine}");
            MethodInfo tickOnce = engineType.GetMethod("RunTickOnceForTestAsync", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
            MethodInfo viewMethod = engineType.GetMethod("View")!;
            MethodInfo getSettingsMethod = engineType.GetMethod("GetSettings")!;
            MethodInfo saveSettingsMethod = engineType.GetMethod("SaveSettings")!;

            // Verify /hh chat command handler was registered on OnChatCommand
            if (!mock.ChatCommandHandlers.TryGetValue("hh", out var hhHandler))
                throw new Exception("Dh5HealerEngine did not register 'hh' on eventProvider.OnChatCommand");

            // Scenario A: Self healthy, Tank Incapacitated at -320 HP (well below default FallbackDeathHp=-200, LifeState=Incapacitated, IncapBonus=300),
            //             Wizard Dead Soulstone (-45 HP, LifeState=Dead)
            mock.Tank.HitPoints = -320;
            mock.Tank.IncapacitatedBonus = 300;
            mock.Wizard.HitPoints = -45;
            await (Task)tickOnce.Invoke(engine, null)!;
            if (mock.LifeStateHydrationCount < 3
                || mock.SoulStoneHydrationCount < 3
                || mock.IncapBonusHydrationCount < 3
                || mock.PositiveMultHydrationCount < 3
                || mock.NegativeMultHydrationCount < 3
                || mock.RepairMultHydrationCount < 3
                || mock.ResurrectWardedHydrationCount < 3)
            {
                throw new Exception(
                    $"Expected >= 3 7-property UpdateProperties hydration calls, observed life={mock.LifeStateHydrationCount}, soul={mock.SoulStoneHydrationCount}, incap={mock.IncapBonusHydrationCount}, pos={mock.PositiveMultHydrationCount}, neg={mock.NegativeMultHydrationCount}, rep={mock.RepairMultHydrationCount}, ward={mock.ResurrectWardedHydrationCount}");
            }

            object view1 = viewMethod.Invoke(engine, null)!;
            string primary1 = (string)view1.GetType().GetProperty("PrimaryText")!.GetValue(view1)!;
            bool isSoul1 = (bool)view1.GetType().GetProperty("IsSoulstone")!.GetValue(view1)!;
            if (primary1 != "DOWN: Tank" || isSoul1)
                throw new Exception($"Expected live Incapacitated Tank at -320 HP prioritized over Dead Soulstone, got '{primary1}' (IsSoulstone={isSoul1})");

            // Verify per-character profile file was automatically created on character detection!
            string charProfilePath = Path.Combine(pluginFolder, "characters", "Argonnessen_HealerSelf.json");
            if (!File.Exists(charProfilePath))
                throw new Exception($"Expected per-character settings file at '{charProfilePath}'");

            // Scenario A2: Out-of-bubble cached HitPoints_IncapacitatedBonus (300 -> cutoff -310) & sticky confirmed-dead Wizard
            // (with /hh range off so out-of-bubble allies are not filtered by cast range).
            await mock.InvokeChatCommandAsync("hh", "range off");
            mock.Tank.InEntityBubble = false;
            mock.Tank.HitPoints = -280; // > -310 -> still healable Incapacitated out of bubble!
            await (Task)tickOnce.Invoke(engine, null)!;
            object viewOutBubbleHealable = viewMethod.Invoke(engine, null)!;
            if ((string)viewOutBubbleHealable.GetType().GetProperty("PrimaryText")!.GetValue(viewOutBubbleHealable)! != "DOWN: Tank"
                || (bool)viewOutBubbleHealable.GetType().GetProperty("IsSoulstone")!.GetValue(viewOutBubbleHealable)!)
            {
                throw new Exception("Out-of-bubble Tank at -280 HP with cached IncapBonus=300 (-310 cutoff) must remain healable Incapacitated");
            }

            mock.Tank.HitPoints = -315; // <= -310 -> transitions to Dead Soulstone out of bubble!
            await (Task)tickOnce.Invoke(engine, null)!;
            object viewOutBubbleDead = viewMethod.Invoke(engine, null)!;
            if ((string)viewOutBubbleDead.GetType().GetProperty("PrimaryText")!.GetValue(viewOutBubbleDead)! != "DEAD — RAISE Tank"
                || !(bool)viewOutBubbleDead.GetType().GetProperty("IsSoulstone")!.GetValue(viewOutBubbleDead)!)
            {
                throw new Exception("Out-of-bubble Tank at -315 HP with cached IncapBonus=300 (-310 cutoff) must transition to Dead Soulstone");
            }

            // Heal Tank back in bubble -> Wizard leaves entity bubble at -45 HP and stays sticky Dead Soulstone even with FallbackDeathHp=0!
            mock.Tank.InEntityBubble = true;
            mock.Tank.HitPoints = 200;
            mock.Tank.LifeStateValue = mock.LifeStateAlive;
            mock.Wizard.InEntityBubble = false;
            await mock.InvokeChatCommandAsync("hh", "deathhp off");
            await (Task)tickOnce.Invoke(engine, null)!;
            object view2 = viewMethod.Invoke(engine, null)!;
            string primary2 = (string)view2.GetType().GetProperty("PrimaryText")!.GetValue(view2)!;
            bool isSoul2 = (bool)view2.GetType().GetProperty("IsSoulstone")!.GetValue(view2)!;
            if (primary2 != "DEAD — RAISE Wizard" || !isSoul2)
                throw new Exception($"Expected out-of-bubble sticky Dead Soulstone Wizard after Tank healed (with FallbackDeathHp=0), got '{primary2}' (IsSoulstone={isSoul2})");
            mock.Wizard.InEntityBubble = true;
            await mock.InvokeChatCommandAsync("hh", "range 30");

            Console.WriteLine($"PASS Async TickAsync 7-property hydration, -320 HP live Incap, cached IncapBonus, sticky out-of-bubble Dead, and per-char profile");

            // Scenario B: Party.OnMemberConnectionChanged disconnects Wizard -> alert clears!
            await mock.RaisePartyConnectionChangedAsync(mock.Wizard.Id, false);
            await (Task)tickOnce.Invoke(engine, null)!;
            object view3 = viewMethod.Invoke(engine, null)!;
            string sev3 = view3.GetType().GetProperty("Severity")!.GetValue(view3)!.ToString()!;
            if (sev3 != "None")
                throw new Exception($"Disconnected member via Party.OnMemberConnectionChanged must suppress alert, got Severity={sev3}");
            Console.WriteLine("PASS eventProvider.Party.OnMemberConnectionChanged connection tracking");

            // Scenario C: Targetless InvokeHotbar Quick-Heal via /hh heal without calling SelectObject!
            mock.Tank.HitPoints = 60; // 30% low HP
            await (Task)tickOnce.Invoke(engine, null)!;
            object settingsObj = getSettingsMethod.Invoke(engine, null)!;
            settingsObj.GetType().GetProperty("QuickHealHotbar")!.SetValue(settingsObj, 2);
            settingsObj.GetType().GetProperty("QuickHealSlot")!.SetValue(settingsObj, 4);
            saveSettingsMethod.Invoke(engine, new[] { settingsObj });

            int selectBefore = mock.SelectObjectCalls;
            await mock.InvokeChatCommandAsync("hh", "heal");
            if (mock.InvokeHotbarCalls.Count != 1
                || mock.InvokeHotbarCalls[0].Bar != 1u
                || mock.InvokeHotbarCalls[0].Slot != 3u
                || mock.InvokeHotbarCalls[0].TargetId != mock.Tank.Id
                || mock.SelectObjectCalls != selectBefore)
            {
                throw new Exception($"Expected targetless InvokeHotbar(1, 3, {mock.Tank.Id}) with 0 SelectObject calls");
            }
            Console.WriteLine("PASS Targetless InvokeHotbar Quick-Heal (zero target loss)");

            // Scenario D: /hh commands (hp, deathhp 350/off/-450, range, theme cannith/feywild, raid, mute, score, status) + debounced per-char JSON persistence
            await mock.InvokeChatCommandAsync("hh", "hp 65");
            await mock.InvokeChatCommandAsync("hh", "deathhp 350");
            if ((int)getSettingsMethod.Invoke(engine, null)!.GetType().GetProperty("FallbackDeathHp")!.GetValue(getSettingsMethod.Invoke(engine, null)!)! != -350)
                throw new Exception("/hh deathhp 350 did not set FallbackDeathHp=-350");
            await mock.InvokeChatCommandAsync("hh", "deathhp off");
            if ((int)getSettingsMethod.Invoke(engine, null)!.GetType().GetProperty("FallbackDeathHp")!.GetValue(getSettingsMethod.Invoke(engine, null)!)! != 0)
                throw new Exception("/hh deathhp off did not set FallbackDeathHp=0");
            await mock.InvokeChatCommandAsync("hh", "deathhp -450");
            await mock.InvokeChatCommandAsync("hh", "theme cannith");
            await mock.InvokeChatCommandAsync("hh", "theme feywild");
            // RaidHudEnabled now defaults to true (schema v1): first /hh raid toggles true -> false, second toggles false -> true!
            await mock.InvokeChatCommandAsync("hh", "raid");
            if ((bool)getSettingsMethod.Invoke(engine, null)!.GetType().GetProperty("RaidHudEnabled")!.GetValue(getSettingsMethod.Invoke(engine, null)!)!)
                throw new Exception("First /hh raid should toggle default RaidHudEnabled=true -> false");
            await mock.InvokeChatCommandAsync("hh", "raid");
            await mock.InvokeChatCommandAsync("hh", "mute Tank");
            await mock.InvokeChatCommandAsync("hh", "status");
            await mock.InvokeChatCommandAsync("hh", "score");
            if (mock.PrintedChatLines.Count < 10
                || !mock.PrintedChatLines.Any(l => l.Contains("DeathHP=-450", StringComparison.Ordinal) && l.Contains("Scan=", StringComparison.Ordinal)))
            {
                throw new Exception($"Expected >= 10 Print() chat replies including DeathHP=-450 & Scan= in /hh status, got {mock.PrintedChatLines.Count}");
            }

            // Wait past the 250ms debounce timer and verify per-character JSON & shared Theme sync!
            bool charPersisted = await WaitForJsonConditionAsync(
                charProfilePath,
                root => root.GetProperty("HpThresholdPercent").GetInt32() == 65
                    && root.GetProperty("FallbackDeathHp").GetInt32() == -450
                    && root.GetProperty("Theme").GetString() == "FeywildTwilight"
                    && root.GetProperty("RaidHudEnabled").GetBoolean());
            if (!charPersisted)
            {
                throw new Exception("DH 5 per-character settings persistence via /hh commands did not write expected values");
            }
            bool sharedSynced = await WaitForJsonConditionAsync(
                Path.Combine(pluginFolder, "healers-helper.json"),
                root => root.GetProperty("Theme").GetString() == "FeywildTwilight");
            if (!sharedSynced)
            {
                throw new Exception("Shared healers-helper.json Theme did not sync with SaveForCharacter");
            }
            await mock.InvokeChatCommandAsync("hh", "mute clear");
            Console.WriteLine("PASS /hh chat commands (incl. /hh deathhp & /hh range), 3 UiThemes, and debounced per-character JSON persistence");

            // Scenario E: SetHotkeyCaptureActive(true) suppresses live hotkey dispatch + deleted entity hydration guard
            MethodInfo setCaptureMethod = engineType.GetMethod("SetHotkeyCaptureActive", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
            setCaptureMethod.Invoke(engine, new object[] { true });
            if (OperatingSystem.IsWindows())
            {
                await mock.RaiseSdkKeyDownAsync(0x4B, ctrl: true, shift: true, alt: false); // Ctrl+Shift+K (TogglePlugin)
                await (Task)tickOnce.Invoke(engine, null)!;
                bool stillEnabledAfterCapture = (bool)getSettingsMethod.Invoke(engine, null)!.GetType().GetProperty("PluginEnabled")!.GetValue(getSettingsMethod.Invoke(engine, null)!)!;
                if (!stillEnabledAfterCapture)
                    throw new Exception("SetHotkeyCaptureActive(true) failed to suppress live TogglePlugin hotkey during recording");
            }
            setCaptureMethod.Invoke(engine, new object[] { false });

            // Deleted entity must skip UpdateProperties hydration cleanly without crashing.
            int hydrationsBeforeDeleted = mock.LifeStateHydrationCount;
            mock.Tank.IsDeleted = true;
            await (Task)tickOnce.Invoke(engine, null)!;
            mock.Tank.IsDeleted = false;
            if (mock.LifeStateHydrationCount - hydrationsBeforeDeleted > 2)
                throw new Exception($"Expected deleted Tank entity to skip UpdateProperties hydration (delta={mock.LifeStateHydrationCount - hydrationsBeforeDeleted})");
            Console.WriteLine("PASS SetHotkeyCaptureActive(true) suppression and deleted-entity UpdateProperties guard");

            // Scenario G: 12-member batched 2-wave hydration of all 7 property IDs + scan telemetry
            mock.ResetHydrationCounters();
            var raidActors = new List<MockActor>(11) { mock.Tank, mock.Wizard };
            mock.Tank.HitPoints = 200;
            mock.Tank.LifeStateValue = mock.LifeStateAlive;
            mock.Wizard.HitPoints = 200;
            mock.Wizard.LifeStateValue = mock.LifeStateAlive;
            await mock.RaisePartyConnectionChangedAsync(mock.Wizard.Id, true);
            for (int r = 1; r <= 9; r++)
            {
                raidActors.Add(new MockActor
                {
                    Id = 0x0200000000000100UL + (ulong)r,
                    Name = $"Raider{r}",
                    HitPoints = 300,
                    MaxHitPoints = 300,
                    LifeStateValue = mock.LifeStateAlive
                });
            }
            mock.SetPartyMembers(raidActors);
            mock.WaveDelayMs = 25;
            await (Task)tickOnce.Invoke(engine, null)!;
            mock.WaveDelayMs = 0;

            int lastScanMembers = (int)engineType.GetProperty("LastScanMemberCount", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(engine)!;
            double lastScanMs = (double)engineType.GetProperty("LastScanDurationMs", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(engine)!;
            if (mock.MaxConcurrentGetEntity < 12 || mock.MaxConcurrentUpdateProperties < 12)
                throw new Exception($"Expected concurrent 2-wave 12-member scan (MaxConcurrentGetEntity={mock.MaxConcurrentGetEntity}, MaxConcurrentUpdateProperties={mock.MaxConcurrentUpdateProperties})");
            if (mock.LifeStateHydrationCount < 12
                || mock.SoulStoneHydrationCount < 12
                || mock.IncapBonusHydrationCount < 12
                || mock.PositiveMultHydrationCount < 12
                || mock.NegativeMultHydrationCount < 12
                || mock.RepairMultHydrationCount < 12
                || mock.ResurrectWardedHydrationCount < 12)
            {
                throw new Exception("Not all 7 properties were hydrated across all 12 raid members");
            }
            if (lastScanMembers != 12 || lastScanMs <= 0.0)
                throw new Exception($"Expected scan telemetry for 12 members (>0ms), got count={lastScanMembers}, ms={lastScanMs:0.0}");
            Console.WriteLine($"PASS 12-member batched 2-wave hydration of all 7 properties (concurrency Wave1={mock.MaxConcurrentGetEntity}, Wave2={mock.MaxConcurrentUpdateProperties}, {lastScanMs:0.0}ms)");

            // Scenario H: Heal-blocked (0x10000B60=0f), raise-warded (0x1000CD04=1), and out-of-range (55m > 30m via 160f landblock math)
            //             skipped in favor of in-range 20m ally with clear chat skip messages + InvokeAction spell mode!
            mock.Self.Region = 1;
            mock.Self.InstanceId = 42;
            mock.Self.LandblockX = 10;
            mock.Self.LandblockY = 10;
            mock.Self.Position = new Vector3(150f, 0f, 0f); // World X = 1750m

            var paleMaster = new MockActor
            {
                Id = 0x0200000000000201UL,
                Name = "PaleMaster",
                HitPoints = -5,
                MaxHitPoints = 300,
                LifeStateValue = mock.LifeStateIncap,
                PositiveHealingMultiplier = 0.0f,
                NegativeHealingMultiplier = -1.0f,
                CreatureGenus = 0x400UL,
                Region = 1,
                InstanceId = 42,
                LandblockX = 10,
                LandblockY = 10,
                Position = new Vector3(160f, 0f, 0f) // 10m away, heal-blocked!
            };
            var wardedDead = new MockActor
            {
                Id = 0x0200000000000202UL,
                Name = "WardedDead",
                HitPoints = -50,
                MaxHitPoints = 300,
                LifeStateValue = mock.LifeStateDead,
                ResurrectWarded = 1,
                Region = 1,
                InstanceId = 42,
                LandblockX = 10,
                LandblockY = 10,
                Position = new Vector3(155f, 0f, 0f) // 5m away, resurrect-warded!
            };
            var farTank = new MockActor
            {
                Id = 0x0200000000000203UL,
                Name = "FarTank",
                HitPoints = -20,
                MaxHitPoints = 400,
                LifeStateValue = mock.LifeStateIncap,
                Region = 1,
                InstanceId = 42,
                LandblockX = 11,
                LandblockY = 10,
                Position = new Vector3(45f, 0f, 0f) // World X = 160*11 + 45 = 1805 -> 55m > 30m!
            };
            var nearAlly = new MockActor
            {
                Id = 0x0200000000000204UL,
                Name = "NearAlly",
                HitPoints = 75,
                MaxHitPoints = 300,
                LifeStateValue = mock.LifeStateAlive,
                PositiveHealingMultiplier = 1.0f,
                Region = 1,
                InstanceId = 42,
                LandblockX = 11,
                LandblockY = 10,
                Position = new Vector3(10f, 0f, 0f) // World X = 160*11 + 10 = 1770 -> 20m <= 30m!
            };
            mock.SetPartyMembers([paleMaster, wardedDead, farTank, nearAlly]);
            await mock.InvokeChatCommandAsync("hh", "range 30");

            // Switch Quick-Cast to direct InvokeAction spell mode (Hotbar=0, SpellDid>0)
            const uint healSpellDid = 0x70012345u;
            const uint raiseSpellDid = 0x70054321u;
            object spellSettings = getSettingsMethod.Invoke(engine, null)!;
            spellSettings.GetType().GetProperty("QuickHealHotbar")!.SetValue(spellSettings, 0);
            spellSettings.GetType().GetProperty("QuickRaiseHotbar")!.SetValue(spellSettings, 0);
            spellSettings.GetType().GetProperty("QuickHealSpellDid")!.SetValue(spellSettings, (int)healSpellDid);
            spellSettings.GetType().GetProperty("QuickRaiseSpellDid")!.SetValue(spellSettings, (int)raiseSpellDid);
            saveSettingsMethod.Invoke(engine, new[] { spellSettings });

            await (Task)tickOnce.Invoke(engine, null)!;
            object viewFiltered = viewMethod.Invoke(engine, null)!;
            string filteredPrimary = (string)viewFiltered.GetType().GetProperty("PrimaryText")!.GetValue(viewFiltered)!;
            if (!filteredPrimary.Contains("NearAlly", StringComparison.Ordinal))
                throw new Exception($"Expected heal-blocked/warded/55m allies skipped in favor of 20m NearAlly, got '{filteredPrimary}'");

            int chatBeforeSkipHeal = mock.PrintedChatLines.Count;
            int selectBeforeInvokeAction = mock.SelectObjectCalls;
            await mock.InvokeChatCommandAsync("hh", "heal");
            if (mock.InvokeActionCalls.Count != 1
                || mock.InvokeActionCalls[0].Did != healSpellDid
                || mock.InvokeActionCalls[0].TargetId != nearAlly.Id
                || mock.SelectObjectCalls != selectBeforeInvokeAction)
            {
                throw new Exception($"Expected InvokeAction(0x{healSpellDid:X}, {nearAlly.Id}) with 0 SelectObject calls");
            }
            var newChatLines = mock.PrintedChatLines.Skip(chatBeforeSkipHeal).ToList();
            string combinedSkipChat = string.Join(" | ", newChatLines);
            if (!combinedSkipChat.Contains("PaleMaster", StringComparison.Ordinal)
                || !combinedSkipChat.Contains("WardedDead", StringComparison.Ordinal)
                || !combinedSkipChat.Contains("FarTank", StringComparison.Ordinal)
                || !combinedSkipChat.Contains("55", StringComparison.Ordinal))
            {
                throw new Exception($"Expected clear chat skip reasons for PaleMaster, WardedDead, and FarTank (55m), got: {combinedSkipChat}");
            }

            // Immediate /hh range update BEFORE next tick: FarTank (55m, Incap) must immediately become actionable!
            mock.InvokeActionCalls.Clear();
            await mock.InvokeChatCommandAsync("hh", "range 60");
            await mock.InvokeChatCommandAsync("hh", "heal");
            if (mock.InvokeActionCalls.Count != 1
                || mock.InvokeActionCalls[0] != (healSpellDid, farTank.Id))
            {
                throw new Exception($"Expected immediate /hh range 60 -> /hh heal (without tick) to heal 55m FarTank, observed: {string.Join(", ", mock.InvokeActionCalls)}");
            }
            await mock.InvokeChatCommandAsync("hh", "range 30");
            Console.WriteLine("PASS Range (55m>30m via 160f landblock math), immediate /hh range recompute, heal-block (0x10000B60=0f), raise-ward (0x1000CD04=1), chat skip messages, and InvokeAction spell mode");

            // Scenario I: 2-attempt 1.2s raise lockout promotes 2nd soulstone to Banner & Quick-Cast + formats duration as :0.0s!
            var deadOne = new MockActor
            {
                Id = 0x0200000000000301UL,
                Name = "DeadOne",
                HitPoints = -40,
                MaxHitPoints = 300,
                LifeStateValue = mock.LifeStateDead,
                Region = 1,
                InstanceId = 42,
                LandblockX = 10,
                LandblockY = 10,
                Position = new Vector3(160f, 0f, 0f) // 10m away
            };
            var deadTwo = new MockActor
            {
                Id = 0x0200000000000302UL,
                Name = "DeadTwo",
                HitPoints = -40,
                MaxHitPoints = 300,
                LifeStateValue = mock.LifeStateDead,
                Region = 1,
                InstanceId = 42,
                LandblockX = 10,
                LandblockY = 10,
                Position = new Vector3(162f, 0f, 0f) // 12m away
            };
            mock.SetPartyMembers([deadOne, deadTwo]);
            await (Task)tickOnce.Invoke(engine, null)!;

            mock.InvokeActionCalls.Clear();
            await mock.InvokeChatCommandAsync("hh", "heal"); // Attempt 1 -> DeadOne
            await mock.InvokeChatCommandAsync("hh", "heal"); // Attempt 2 within 1.2s -> DeadOne + triggers 4.5s lockout!
            MethodInfo isRaiseLockedMethod = engineType.GetMethod("IsRaiseLockedOut", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
            bool deadOneLocked = (bool)isRaiseLockedMethod.Invoke(engine, new object[] { deadOne.Id })!;
            if (!deadOneLocked)
                throw new Exception("Expected DeadOne to be raise-locked after 2 attempts within 1.2s");

            // Center Alert Banner must immediately promote DeadTwo (and NOT stay stuck on locked DeadOne)!
            object viewAfterLockout = viewMethod.Invoke(engine, null)!;
            string lockedBannerPrimary = (string)viewAfterLockout.GetType().GetProperty("PrimaryText")!.GetValue(viewAfterLockout)!;
            if (lockedBannerPrimary != "DEAD — RAISE DeadTwo")
                throw new Exception($"Expected Center Alert Banner to promote DeadTwo when DeadOne is raise-locked, got '{lockedBannerPrimary}'");

            // Direct QuickCastOnMember on locked DeadOne must report valid decimal seconds (e.g. "4.5s", never "51s" / "41s")!
            MethodInfo getMembersMethod = engineType.GetMethod("GetMembers")!;
            Array liveMembers = (Array)getMembersMethod.Invoke(engine, null)!;
            object deadOneSnap = liveMembers.Cast<object>().Single(m => (ulong)m.GetType().GetProperty("Id")!.GetValue(m)! == deadOne.Id);
            MethodInfo quickCastMemberMethod = engineType.GetMethod("QuickCastOnMember")!;
            object?[] qcArgs = [deadOneSnap, null];
            bool lockedCastOk = (bool)quickCastMemberMethod.Invoke(engine, qcArgs)!;
            string lockedSummary = (string)(qcArgs[1] ?? "");
            if (lockedCastOk
                || !System.Text.RegularExpressions.Regex.IsMatch(lockedSummary, @"raise lockout [0-4]\.\ds"))
            {
                throw new Exception($"Expected decimal raise lockout duration ([0-4].Xs) on skipped DeadOne, got ok={lockedCastOk}, summary='{lockedSummary}'");
            }

            await mock.InvokeChatCommandAsync("hh", "heal"); // Attempt 3 -> advances to DeadTwo!
            if (mock.InvokeActionCalls.Count != 3
                || mock.InvokeActionCalls[0] != (raiseSpellDid, deadOne.Id)
                || mock.InvokeActionCalls[1] != (raiseSpellDid, deadOne.Id)
                || mock.InvokeActionCalls[2] != (raiseSpellDid, deadTwo.Id))
            {
                throw new Exception($"Expected 2-attempt raise lockout on DeadOne then advance to DeadTwo, observed: {string.Join(", ", mock.InvokeActionCalls)}");
            }
            Console.WriteLine($"PASS 2-attempt 1.2s raise lockout promotes DeadTwo to banner & Quick-Cast, with :0.0s lockout format ('{lockedSummary}')");

            // Scenario I2: Verify UI ApplySpellDidToDraft auto-zeros hotbar when setting positive Spell DID
            Type uiType = pluginAsm.GetType("VoK.HealersHelper.Dh5HealersHelperUi")!;
            MethodInfo applySpellDid = uiType.GetMethod("ApplySpellDidToDraft", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
            object draftSettings = getSettingsMethod.Invoke(engine, null)!;
            draftSettings.GetType().GetProperty("QuickHealHotbar")!.SetValue(draftSettings, 3);
            draftSettings.GetType().GetProperty("QuickRaiseHotbar")!.SetValue(draftSettings, 4);
            applySpellDid.Invoke(null, new object[] { draftSettings, false, (int)healSpellDid });
            applySpellDid.Invoke(null, new object[] { draftSettings, true, (int)raiseSpellDid });
            if ((int)draftSettings.GetType().GetProperty("QuickHealHotbar")!.GetValue(draftSettings)! != 0
                || (int)draftSettings.GetType().GetProperty("QuickRaiseHotbar")!.GetValue(draftSettings)! != 0)
            {
                throw new Exception("ApplySpellDidToDraft did not auto-zero QuickHealHotbar/QuickRaiseHotbar when setting positive Spell DIDs");
            }
            Console.WriteLine("PASS UI ApplySpellDidToDraft auto-zeros Hotbar when positive Spell DID is entered/picked");

            // Scenario K: Priority Cooldown Quick-Cast Rotation (single Wave 2 self hydration, server CD skip,
            //             OnHotbarUsage local CD skip, 0-charge skip, InvokeHotbar==false immediate fallthrough,
            //             all-on-cooldown message, and lock-free GetQuickCastReadinessSnapshot badges!)
            Type qcEntryType = pluginAsm.GetType("VoK.HealersHelper.QuickCastEntry")!;
            const uint healDid1 = 0x71000001u;
            const uint renewalDid2 = 0x71000002u;
            const uint cureDid3 = 0x71000003u;
            const uint timerProp1 = 0x20000001u;
            const uint chargeProp2 = 0x20000010u;

            mock.RegisterWeenie(healDid1, "Heal", new Dictionary<uint, object>
            {
                [0x10001AE6u] = true,       // Action_IsActive
                [0x10003BE4u] = 35,         // Action_SpCost
                [0x10001DCBu] = 6.0,        // Action_CooldownDuration1
                [0x10001DCAu] = timerProp1  // Action_CooldownTimer1 (PropertyID!)
            });
            mock.RegisterWeenie(renewalDid2, "Renewal", new Dictionary<uint, object>
            {
                [0x10001AE6u] = true,
                [0x10003BE4u] = 10,
                [0x10001DCBu] = 3.0,
                [0x100041BDu] = chargeProp2 // Action_PropertyRequiredToBeNonZero (PropertyID!)
            });
            mock.RegisterWeenie(cureDid3, "Cure Critical Wounds", new Dictionary<uint, object>
            {
                [0x10001AE6u] = true,
                [0x10003BE4u] = 25,
                [0x10001DCBu] = 2.0
            });
            mock.HotbarSlots.Clear();
            mock.HotbarSlots.Add(new MockHotbarSlot(Bar0: 1, Slot0: 0, RefDid: healDid1, ItemIid: 0, ShortcutType: 1)); // Bar 2 Slot 1 -> Heal
            mock.HotbarSlots.Add(new MockHotbarSlot(Bar0: 1, Slot0: 2, RefDid: cureDid3, ItemIid: 0, ShortcutType: 1)); // Bar 2 Slot 3 -> Cure Critical
            mock.HotbarSlots.Add(new MockHotbarSlot(Bar0: 1, Slot0: 9, RefDid: 0, ItemIid: 0, ShortcutType: 18));       // Weapon set (must be ignored)

            var injuredAlly = new MockActor
            {
                Id = 0x0200000000000401UL,
                Name = "RotationTarget",
                HitPoints = 40,
                MaxHitPoints = 400,
                LifeStateValue = mock.LifeStateAlive,
                PositiveHealingMultiplier = 1.0f,
                Region = 1,
                InstanceId = 42,
                LandblockX = 10,
                LandblockY = 10,
                Position = new Vector3(155f, 0f, 0f)
            };
            mock.SetPartyMembers([injuredAlly]);

            Array healRotation = Array.CreateInstance(qcEntryType, 3);
            healRotation.SetValue(Activator.CreateInstance(qcEntryType, 2, 1, 0u, "Heal", 0.0, true), 0);          // #1 Hotbar B2S1 (resolved via GetHotbarMap -> healDid1!)
            healRotation.SetValue(Activator.CreateInstance(qcEntryType, 0, 0, renewalDid2, "Renewal", 0.0, true), 1); // #2 Direct Action (with charge prop)
            healRotation.SetValue(Activator.CreateInstance(qcEntryType, 2, 3, 0u, "Cure Critical", 0.0, true), 2); // #3 Hotbar B2S3

            object rotSettings = getSettingsMethod.Invoke(engine, null)!;
            rotSettings.GetType().GetProperty("QuickHealPriority")!.SetValue(rotSettings, healRotation);
            saveSettingsMethod.Invoke(engine, new[] { rotSettings });

            // Populate hotbar map via ScanBuildAbilitiesAsync or tick refresh (force hotbar refresh by running a scan)
            MethodInfo scanBuildMethod = engineType.GetMethod("ScanBuildAbilitiesAsync", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
            _ = await (Task<object?>)InvokeGenericTaskAsObjectAsync(scanBuildMethod, engine);

            // Set #1 on 5s server cooldown, #2 has 3 charges -> single Wave 2 UpdateProperties on Self must hydrate 7 standard + timerProp1 + chargeProp2!
            mock.ServerTimestamp = 1000.0;
            mock.Self.DoubleProps[timerProp1] = 1005.0;
            mock.Self.IntProps[chargeProp2] = 3;
            mock.SelfUpdatePropertiesCalls.Clear();
            await (Task)tickOnce.Invoke(engine, null)!;

            if (mock.SelfUpdatePropertiesCalls.Count != 1
                || !mock.SelfUpdatePropertiesCalls[0].Contains(LifeStatePropertyId)
                || !mock.SelfUpdatePropertiesCalls[0].Contains(timerProp1)
                || !mock.SelfUpdatePropertiesCalls[0].Contains(chargeProp2))
            {
                throw new Exception($"Expected single Wave 2 UpdateProperties on Self hydrating 7 standard + timerProp1 + chargeProp2, calls={mock.SelfUpdatePropertiesCalls.Count}");
            }

            // Trigger /hh heal -> skips #1 (server CD) and invokes #2 (Renewal via InvokeAction)!
            mock.InvokeHotbarCalls.Clear();
            mock.InvokeActionCalls.Clear();
            await mock.InvokeChatCommandAsync("hh", "heal");
            if (mock.InvokeActionCalls.Count != 1 || mock.InvokeActionCalls[0] != (renewalDid2, injuredAlly.Id) || mock.InvokeHotbarCalls.Count != 0)
                throw new Exception($"Expected server-CD skip #1 -> #2 InvokeAction(Renewal), got actions={mock.InvokeActionCalls.Count}, hotbars={mock.InvokeHotbarCalls.Count}");

            // Verify lock-free GetQuickCastReadinessSnapshot reports #1 OnCooldown and #2 OnCooldown (local 3s CD after cast).
            MethodInfo getReadinessMethod = engineType.GetMethod("GetQuickCastReadinessSnapshot", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
            object readinessSnap = getReadinessMethod.Invoke(engine, null)!;
            Array healReadinessArr = (Array)readinessSnap.GetType().GetProperty("HealReadiness")!.GetValue(readinessSnap)!;
            string r0State = healReadinessArr.GetValue(0)!.GetType().GetProperty("State")!.GetValue(healReadinessArr.GetValue(0))!.ToString()!;
            string r1State = healReadinessArr.GetValue(1)!.GetType().GetProperty("State")!.GetValue(healReadinessArr.GetValue(1))!.ToString()!;
            string r2State = healReadinessArr.GetValue(2)!.GetType().GetProperty("State")!.GetValue(healReadinessArr.GetValue(2))!.ToString()!;
            if (r0State != "OnCooldown" || r1State != "OnCooldown" || r2State != "Ready")
                throw new Exception($"Expected readiness states [OnCooldown, OnCooldown, Ready], got [{r0State}, {r1State}, {r2State}]");

            // Clear #1 server CD, fire manual OnHotbarUsage(B2S1) -> local CD; set #2 to 0 charges -> /hh heal must skip #1 & #2 and cast #3 (B2S3)!
            mock.Self.DoubleProps[timerProp1] = 0.0;
            mock.Self.IntProps[chargeProp2] = 0;
            await (Task)tickOnce.Invoke(engine, null)!;
            await mock.RaiseHotbarUsageAsync(bar0: 1, slot0: 0, refDid: healDid1);

            mock.InvokeHotbarCalls.Clear();
            mock.InvokeActionCalls.Clear();
            await mock.InvokeChatCommandAsync("hh", "heal");
            if (mock.InvokeHotbarCalls.Count != 1 || mock.InvokeHotbarCalls[0] != (1u, 2u, injuredAlly.Id))
                throw new Exception($"Expected OnHotbarUsage local CD on #1 + 0-charge on #2 to cast #3 (Bar 2 Slot 3), got {string.Join(", ", mock.InvokeHotbarCalls)}");

            // Now all 3 are unavailable (#1 local CD, #2 0 CHG, #3 local CD) -> /hh heal must report unavailable cleanly!
            int chatBeforeAllCd = mock.PrintedChatLines.Count;
            await mock.InvokeChatCommandAsync("hh", "heal");
            string allCdChat = string.Join(" | ", mock.PrintedChatLines.Skip(chatBeforeAllCd));
            if (!allCdChat.Contains("unavailable", StringComparison.OrdinalIgnoreCase)
                || !allCdChat.Contains("0 CHG", StringComparison.Ordinal))
            {
                throw new Exception($"Expected descriptive all-unavailable chat message with 0 CHG, got: {allCdChat}");
            }

            // Test InvokeHotbar == false immediate fallthrough in the SAME press!
            Array fallthroughRot = Array.CreateInstance(qcEntryType, 2);
            fallthroughRot.SetValue(Activator.CreateInstance(qcEntryType, 5, 1, 0u, "DeclinedSlot", 0.0, true), 0);
            fallthroughRot.SetValue(Activator.CreateInstance(qcEntryType, 5, 2, 0u, "BackupHeal", 0.0, true), 1);
            object ftSettings = getSettingsMethod.Invoke(engine, null)!;
            ftSettings.GetType().GetProperty("QuickHealPriority")!.SetValue(ftSettings, fallthroughRot);
            saveSettingsMethod.Invoke(engine, new[] { ftSettings });

            mock.InvokeHotbarCalls.Clear();
            mock.InvokeHotbarReturnOverride = (bar0, slot0, _) => !(bar0 == 4 && slot0 == 0); // Bar 5 Slot 1 declines!
            await mock.InvokeChatCommandAsync("hh", "heal");
            mock.InvokeHotbarReturnOverride = null;
            if (mock.InvokeHotbarCalls.Count != 2
                || mock.InvokeHotbarCalls[0] != (4u, 0u, injuredAlly.Id)
                || mock.InvokeHotbarCalls[1] != (4u, 1u, injuredAlly.Id))
            {
                throw new Exception($"Expected InvokeHotbar==false on #1 to immediately fall through to #2 in same press, got: {string.Join(", ", mock.InvokeHotbarCalls)}");
            }
            Console.WriteLine("PASS Priority Cooldown Rotation: single Wave 2 self hydration, server CD, OnHotbarUsage local CD, 0-charge, InvokeHotbar==false fallthrough, & all-unavailable chat");

            // Scenario L: Async Build & Hotbar Ability Scanner (Hotbars + Spellbooks + Enhancements/Destinies + Feats) + 250-skill search filter + UI AddQuickCastEntryToDraft
            const uint harmSpellDid = 0x72000001u;
            const uint cocoonCellDid = 0x72000010u;
            const uint cocoonFeatDid = 0x72000011u;
            const uint cocoonActionDid = 0x72000012u;
            const uint passiveEnhDid = 0x72000019u;
            const uint lohFeatDid = 0x72000020u;
            const uint lohActionDid = 0x72000021u;
            const uint passiveFeatDid = 0x72000029u;

            mock.RegisterWeenie(harmSpellDid, "Harm", new Dictionary<uint, object>
            {
                [0x10001AE6u] = true,
                [0x1000275Cu] = true, // Action_IsHarmful!
                [0x10003BE4u] = 35
            });
            mock.RegisterWeenie(cocoonCellDid, "Rejuvenation Cocoon Cell", new Dictionary<uint, object>
            {
                [0x10005CFDu] = cocoonFeatDid // EnhancementCell -> Feat
            });
            mock.RegisterWeenie(cocoonFeatDid, "Rejuvenation Cocoon", new Dictionary<uint, object>
            {
                [0x10001AE9u] = cocoonActionDid // Feat -> executable Action DID
            });
            mock.RegisterWeenie(cocoonActionDid, "Rejuvenation Cocoon", new Dictionary<uint, object>
            {
                [0x10001AE6u] = true,
                [0x10003BE4u] = 12,
                [0x10001DCBu] = 12.0
            });
            mock.RegisterWeenie(passiveEnhDid, "+2 Constitution", new Dictionary<uint, object>()); // Passive: must be skipped!

            mock.RegisterWeenie(lohFeatDid, "Lay on Hands", new Dictionary<uint, object>
            {
                [0x10001AE9u] = lohActionDid
            });
            mock.RegisterWeenie(lohActionDid, "Lay on Hands", new Dictionary<uint, object>
            {
                [0x10001AE6u] = true,
                [0x10001DCBu] = 3.0
            });
            mock.RegisterWeenie(passiveFeatDid, "Toughness", new Dictionary<uint, object>()); // Passive feat: must be skipped!

            mock.PreparedSpellDids.Clear();
            mock.PreparedSpellDids.Add(healDid1);
            mock.PreparedSpellDids.Add(harmSpellDid);
            mock.DestinyTrees.Clear();
            mock.DestinyTrees.Add(("Exalted Angel", [cocoonCellDid, passiveEnhDid]));
            mock.CharacterBuildFeatDids.Clear();
            mock.CharacterBuildFeatDids.Add(lohFeatDid);
            mock.CharacterBuildFeatDids.Add(passiveFeatDid);

            Array scanned = (Array)(await InvokeGenericTaskAsObjectAsync(scanBuildMethod, engine))!;
            var scannedList = scanned.Cast<object>().ToList();
            bool hasHotbarHeal = scannedList.Any(e => (int)e.GetType().GetProperty("Hotbar")!.GetValue(e)! == 2 && (int)e.GetType().GetProperty("Slot")!.GetValue(e)! == 1);
            bool hasSpellHarm = scannedList.Any(e => (uint)e.GetType().GetProperty("ActionDid")!.GetValue(e)! == harmSpellDid && (bool)e.GetType().GetProperty("IsHarmful")!.GetValue(e)!);
            bool hasCocoonResolved = scannedList.Any(e => (uint)e.GetType().GetProperty("ActionDid")!.GetValue(e)! == cocoonActionDid && (string)e.GetType().GetProperty("SourceLabel")!.GetValue(e)! == "Exalted Angel");
            bool hasLohResolved = scannedList.Any(e => (uint)e.GetType().GetProperty("ActionDid")!.GetValue(e)! == lohActionDid);
            bool hasPassive = scannedList.Any(e => (uint)e.GetType().GetProperty("ActionDid")!.GetValue(e)! is passiveEnhDid or passiveFeatDid);
            if (!hasHotbarHeal || !hasSpellHarm || !hasCocoonResolved || !hasLohResolved || hasPassive)
            {
                throw new Exception($"ScanBuildAbilitiesAsync mismatch: hotbar={hasHotbarHeal}, harm={hasSpellHarm}, cocoon={hasCocoonResolved}, loh={hasLohResolved}, passive={hasPassive}, total={scannedList.Count}");
            }

            // Test FilterBuildAbilities on 250+ skills (nonHarmfulOnly=true must exclude Harm and find Rejuvenation Cocoon!)
            Type abilityEntryType = engineType.GetNestedType("BuildAbilityEntry", BindingFlags.NonPublic | BindingFlags.Public)!;
            Type abilityCatType = engineType.GetNestedType("BuildAbilityCategory", BindingFlags.NonPublic | BindingFlags.Public)!;
            object catSpell = Enum.Parse(abilityCatType, "Spell");
            Array bigPool = Array.CreateInstance(abilityEntryType, scannedList.Count + 250);
            for (int i = 0; i < scannedList.Count; i++) bigPool.SetValue(scannedList[i], i);
            for (int i = 0; i < 250; i++)
            {
                string synthName = $"Synthetic Ability {i}";
                object synth = Activator.CreateInstance(
                    abilityEntryType,
                    catSpell, synthName, "Spellbook", 0, 0, (uint)(0x79000000 + i), 6.0, 15, i % 3 == 0, false,
                    $"{synthName} spellbook 0x{0x79000000 + i:x}".ToLowerInvariant())!;
                bigPool.SetValue(synth, scannedList.Count + i);
            }
            MethodInfo filterMethod = engineType.GetMethod("FilterBuildAbilities", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
            Array cocoonMatches = (Array)filterMethod.Invoke(null, new object[] { bigPool, "cocoon angel", 0, true })!;
            Array harmNonHarmful = (Array)filterMethod.Invoke(null, new object[] { bigPool, "harm", 0, true })!;
            Array synthHarmfulFiltered = (Array)filterMethod.Invoke(null, new object[] { bigPool, "0x79000000", 0, true })!;
            Array synthHarmfulAll = (Array)filterMethod.Invoke(null, new object[] { bigPool, "0x79000000", 0, false })!;
            if (cocoonMatches.Length != 1 || harmNonHarmful.Length != 1 || synthHarmfulFiltered.Length != 0 || synthHarmfulAll.Length != 1)
                throw new Exception($"FilterBuildAbilities 250+ skill filter failed: cocoon={cocoonMatches.Length}, harmKept={harmNonHarmful.Length}, synthFiltered={synthHarmfulFiltered.Length}, synthAll={synthHarmfulAll.Length}");

            // Verify UI AddQuickCastEntryToDraft deduplication & cap.
            MethodInfo addQcMethod = uiType.GetMethod("AddQuickCastEntryToDraft", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
            object uiDraft = getSettingsMethod.Invoke(engine, null)!;
            uiDraft.GetType().GetProperty("QuickHealPriority")!.SetValue(uiDraft, Array.CreateInstance(qcEntryType, 0));
            object cocoonQc = Activator.CreateInstance(qcEntryType, 0, 0, cocoonActionDid, "Rejuvenation Cocoon", 0.0, true)!;
            object?[] addArgs1 = [uiDraft, false, cocoonQc, null];
            object?[] addArgs2 = [uiDraft, false, cocoonQc, null];
            bool added1 = (bool)addQcMethod.Invoke(null, addArgs1)!;
            bool addedDup = (bool)addQcMethod.Invoke(null, addArgs2)!;
            if (!added1 || addedDup)
                throw new Exception($"AddQuickCastEntryToDraft expected added1=true, addedDup=false; got {added1}/{addedDup}");
            Console.WriteLine($"PASS Async Build & Hotbar Ability Scanner (4 sources, Enhancement->Action DID, passive skip), 250+ skill filter, & UI draft helper");

            // Scenario M: Round-2 Carbon High audit (#174) regression checks (Bugs #1-#4):
            //   #1: 0x10002253 Feat_Activation_Feat__m_eCounterName (Lay On Hands 0x70000558 -> 0x1000224A)
            //   #2: Spell_Master 0x100011CB keeps castable selector DID + GRS trained feat 0x100025BE/0x10002125 + selfEntity.InstanceProperties
            //   #3: _actionMetaCache recovers cleanly after initial null GetWeenieProperties
            //   #4: Character swap clears scanned abilities & direct CharA -> blank-name CharB isolates CharA profile!
            const uint paladinLohDid = 0x70000558u;
            const uint paladinLohCounterProp = 0x1000224Au;
            mock.RegisterWeenie(paladinLohDid, "Lay On Hands", new Dictionary<uint, object>
            {
                [0x10001AE6u] = true,
                [0x10002253u] = paladinLohCounterProp, // Feat_Activation_Feat__m_eCounterName
                [0x100041BDu] = 0u                     // 0x0 in real client_gamelogic.dat!
            });
            Array lohRot = Array.CreateInstance(qcEntryType, 2);
            lohRot.SetValue(Activator.CreateInstance(qcEntryType, 0, 0, paladinLohDid, "Lay On Hands", 0.0, true), 0);
            lohRot.SetValue(Activator.CreateInstance(qcEntryType, 3, 4, 0u, "Backup Cure", 0.0, true), 1);
            object lohSettings = getSettingsMethod.Invoke(engine, null)!;
            lohSettings.GetType().GetProperty("QuickHealPriority")!.SetValue(lohSettings, lohRot);
            saveSettingsMethod.Invoke(engine, new[] { lohSettings });

            mock.Self.IntProps[paladinLohCounterProp] = 2;
            mock.SelfUpdatePropertiesCalls.Clear();
            await (Task)tickOnce.Invoke(engine, null)!;
            if (mock.SelfUpdatePropertiesCalls.Count != 1 || !mock.SelfUpdatePropertiesCalls[0].Contains(paladinLohCounterProp))
                throw new Exception("Bug #1 regression: Wave 2 self hydration did not include 0x1000224A from 0x10002253");

            object lohReadySnap = getReadinessMethod.Invoke(engine, null)!;
            Array lohReadinessArr = (Array)lohReadySnap.GetType().GetProperty("HealReadiness")!.GetValue(lohReadySnap)!;
            string lohBadge2 = (string)lohReadinessArr.GetValue(0)!.GetType().GetMethod("FormatBadge")!.Invoke(lohReadinessArr.GetValue(0), null)!;
            if (lohBadge2 != "READY (2)")
                throw new Exception($"Bug #1 regression: expected Lay On Hands badge 'READY (2)', got '{lohBadge2}'");

            mock.Self.IntProps[paladinLohCounterProp] = 0;
            await (Task)tickOnce.Invoke(engine, null)!;
            mock.InvokeHotbarCalls.Clear();
            mock.InvokeActionCalls.Clear();
            await mock.InvokeChatCommandAsync("hh", "heal");
            if (mock.InvokeActionCalls.Count != 0 || mock.InvokeHotbarCalls.Count != 1 || mock.InvokeHotbarCalls[0] != (2u, 3u, injuredAlly.Id))
                throw new Exception("Bug #1 regression: 0-charge Lay On Hands (0x10002253) did not skip to #2 Backup Cure");

            // Bug #2: Spell_Master keeps castable selector DID + GRS trained feat 0x100025BE/0x10002125 + InstanceProperties granted feat
            const uint enhSlaCellDid = 0x72000030u;
            const uint enhSlaFeatDid = 0x72000031u;
            const uint slaSelectorDid = 0x70000313u;
            const uint spellMasterDid = 0x700006B5u;
            const uint grsFeatDid = 0x72000040u;
            const uint grsActionDid = 0x72000041u;
            const uint instFeatDid = 0x72000042u;
            const uint instActionDid = 0x72000043u;

            mock.RegisterWeenie(enhSlaCellDid, "Heal SLA Cell", new Dictionary<uint, object> { [0x10005CFDu] = enhSlaFeatDid });
            mock.RegisterWeenie(enhSlaFeatDid, "Heal SLA Feat", new Dictionary<uint, object> { [0x10001AE9u] = slaSelectorDid });
            mock.RegisterWeenie(slaSelectorDid, "Heal SLA", new Dictionary<uint, object> { [0x100011CBu] = spellMasterDid });
            mock.RegisterWeenie(spellMasterDid, "Heal Master", new Dictionary<uint, object>
            {
                [0x10001AE6u] = true,
                [0x10003BE4u] = 40,
                [0x10001DCBu] = 5.0
            });
            mock.RegisterWeenie(grsFeatDid, "Unyielding Sovereignty", new Dictionary<uint, object> { [0x10001AE9u] = grsActionDid });
            mock.RegisterWeenie(grsActionDid, "Unyielding Sovereignty", new Dictionary<uint, object> { [0x10001AE6u] = true, [0x10001DCBu] = 120.0 });
            mock.RegisterWeenie(instFeatDid, "Instance Heal Feat", new Dictionary<uint, object> { [0x10001AE9u] = instActionDid });
            mock.RegisterWeenie(instActionDid, "Instance Heal Feat", new Dictionary<uint, object> { [0x10001AE6u] = true, [0x10001DCBu] = 15.0 });

            MethodInfo resolveMetaMethod = engineType.GetMethod("ResolveActionMetadata", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
            object slaMeta = resolveMetaMethod.Invoke(engine, new object[] { enhSlaCellDid })!;
            uint resolvedSlaDid = (uint)slaMeta.GetType().GetProperty("ResolvedActionDid")!.GetValue(slaMeta)!;
            int resolvedSlaSp = (int)slaMeta.GetType().GetProperty("SpCost")!.GetValue(slaMeta)!;
            if (resolvedSlaDid != slaSelectorDid || resolvedSlaSp != 40)
                throw new Exception($"Bug #2 regression: Spell_Master overwrote castable selector DID (expected 0x{slaSelectorDid:X}/40SP, got 0x{resolvedSlaDid:X}/{resolvedSlaSp}SP)");

            mock.DestinyTrees.Add(("Radiant Servant", [enhSlaCellDid]));
            mock.GrsTrainedFeatDids.Add(grsFeatDid);
            mock.Self.InstanceGrantedFeatDids.Add(instFeatDid);
            Array scannedBug2 = (Array)(await InvokeGenericTaskAsObjectAsync(scanBuildMethod, engine))!;
            var scannedBug2List = scannedBug2.Cast<object>().ToList();
            bool foundSelector = scannedBug2List.Any(e => (uint)e.GetType().GetProperty("ActionDid")!.GetValue(e)! == slaSelectorDid);
            bool foundMaster = scannedBug2List.Any(e => (uint)e.GetType().GetProperty("ActionDid")!.GetValue(e)! == spellMasterDid);
            bool foundGrs = scannedBug2List.Any(e => (uint)e.GetType().GetProperty("ActionDid")!.GetValue(e)! == grsActionDid);
            bool foundInst = scannedBug2List.Any(e => (uint)e.GetType().GetProperty("ActionDid")!.GetValue(e)! == instActionDid);
            if (!foundSelector || foundMaster || !foundGrs || !foundInst)
                throw new Exception($"Bug #2 regression: selector={foundSelector}, master={foundMaster}, grs={foundGrs}, inst={foundInst}");

            // Bug #3: _actionMetaCache recovers cleanly after initial null GetWeenieProperties
            const uint delayedDid = 0x73000001u;
            object missingMeta = resolveMetaMethod.Invoke(engine, new object[] { delayedDid })!;
            if (!string.IsNullOrEmpty((string)missingMeta.GetType().GetProperty("Name")!.GetValue(missingMeta)!))
                throw new Exception("Bug #3 setup: expected empty Name for unregistered DID");
            mock.RegisterWeenie(delayedDid, "DelayedDatHeal", new Dictionary<uint, object>
            {
                [0x10001AE6u] = true,
                [0x10003BE4u] = 25,
                [0x10001DCBu] = 8.0
            });
            object recoveredMeta = resolveMetaMethod.Invoke(engine, new object[] { delayedDid })!;
            string recoveredName = (string)recoveredMeta.GetType().GetProperty("Name")!.GetValue(recoveredMeta)!;
            double recoveredCd = (double)recoveredMeta.GetType().GetProperty("BaseCooldownSeconds")!.GetValue(recoveredMeta)!;
            if (recoveredName != "DelayedDatHeal" || Math.Abs(recoveredCd - 8.0) > 0.01)
                throw new Exception($"Bug #3 regression: _actionMetaCache poisoned by null weenie (got '{recoveredName}', cd={recoveredCd})");

            // Bug #4: Character swap clears scanned abilities & direct CharA -> blank-name CharB isolates CharA profile!
            MethodInfo triggerScanMethod = engineType.GetMethod("TriggerBuildAbilityScan", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
            MethodInfo getScannedMethod = engineType.GetMethod("GetScannedBuildAbilities", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
            triggerScanMethod.Invoke(engine, null);
            for (int w = 0; w < 30 && ((Array)getScannedMethod.Invoke(engine, null)!).Length == 0; w++)
                await Task.Delay(20);
            if (((Array)getScannedMethod.Invoke(engine, null)!).Length == 0)
                throw new Exception("Bug #4 setup: TriggerBuildAbilityScan did not populate scanned abilities");

            await mock.InvokeChatCommandAsync("hh", "hp 66");
            var blankCharB = new MockActor
            {
                Id = 0x0200000000000099UL,
                Name = "", // Simulates first-frame unresolved name ("Self" -> targetCharKey == null)
                HitPoints = 300,
                MaxHitPoints = 300,
                LifeStateValue = mock.LifeStateAlive
            };
            mock.SetActiveSelf(blankCharB);
            await (Task)tickOnce.Invoke(engine, null)!;
            int scannedAfterSwap = ((Array)getScannedMethod.Invoke(engine, null)!).Length;
            string? keyAfterDirectSwap = (string?)engineType.GetProperty("ActiveCharacterKey", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(engine);
            if (scannedAfterSwap != 0 || keyAfterDirectSwap is not null)
                throw new Exception($"Bug #4 regression: direct CharA->blank CharB swap must clear abilities (count={scannedAfterSwap}) and ActiveCharacterKey ({keyAfterDirectSwap})");

            await mock.InvokeChatCommandAsync("hh", "hp 81");
            await Task.Delay(500);
            using (var charADocAfterDirectSwap = JsonDocument.Parse(File.ReadAllText(charProfilePath)))
            {
                if (charADocAfterDirectSwap.RootElement.GetProperty("HpThresholdPercent").GetInt32() != 66)
                    throw new Exception("Bug #4 regression: blank-name CharB contaminated CharA's per-character profile!");
            }
            // Restore HealerSelf for Scenario K (DH5 Scroll/Item Cooldown Spec + DynamicTextFitter) & Scenario J.
            mock.SetActiveSelf(mock.Self);
            await (Task)tickOnce.Invoke(engine, null)!;
            Console.WriteLine("PASS Round-2 Audit Regressions (#1 0x10002253 LOH charges, #2 Spell_Master+GRS+InstanceProps, #3 cache recovery, #4 char-swap isolation)");

            // Scenario K: DH5 Cooldown Spec Parity — Item/Scroll hotbar shortcuts (ItemIid != 0, ShortcutType == 2),
            //             Spell (0x100011AF) -> Spell_Master (0x100011CB) hop, IUInt32Property-only cooldown timer IDs
            //             (where GetUInt32PropertyValue & GetPropertyIdProperty return null!), and float/int/uint timer values!
            const uint healScrollItemDid = 0x74000001u;
            const uint healScrollSpellDid = 0x74000002u;
            const uint healScrollMasterDid = 0x74000003u;
            const uint healScrollTimerPropId = 0x20007401u;
            const uint fallbackScrollItemDid = 0x74000010u;
            const uint fallbackScrollTimerPropId = 0x20007402u;

            // Simulate the live DH5 SDK quirk where GetUInt32PropertyValue AND GetPropertyIdProperty return null
            // on 0x10001DCA/0x100011AF/0x100011CB, leaving ONLY GetProperty(pid) as IUInt32Property!
            mock.RegisterWeenie(healScrollItemDid, "Scroll of Heal", new Dictionary<uint, object>
            {
                [0x100011AFu] = healScrollSpellDid
            }, rawUInt32Only: true);
            mock.RegisterWeenie(healScrollSpellDid, "Heal (Scroll)", new Dictionary<uint, object>
            {
                [0x100011CBu] = healScrollMasterDid
            }, rawUInt32Only: true);
            mock.RegisterWeenie(healScrollMasterDid, "Heal Master", new Dictionary<uint, object>
            {
                [0x10001DCAu] = healScrollTimerPropId,
                [0x10001DCBu] = 6.0
            }, rawUInt32Only: true);
            mock.RegisterWeenie(fallbackScrollItemDid, "Scroll of Mass Cure", new Dictionary<uint, object>
            {
                [0x10001AE6u] = true,
                [0x10001DCAu] = fallbackScrollTimerPropId,
                [0x10001DCBu] = 4.0
            }, rawUInt32Only: true);

            mock.HotbarSlots.Add(new MockHotbarSlot(Bar0: 4, Slot0: 0, RefDid: healScrollItemDid, ItemIid: 0x99000001UL, ShortcutType: 2));
            mock.HotbarSlots.Add(new MockHotbarSlot(Bar0: 4, Slot0: 1, RefDid: fallbackScrollItemDid, ItemIid: 0x99000002UL, ShortcutType: 2));

            // 1. ScanBuildAbilitiesAsync must include ItemIid != 0 scroll shortcuts with resolved Name & ActionDid!
            Array scannedScrolls = (Array)(await InvokeGenericTaskAsObjectAsync(scanBuildMethod, engine))!;
            object? healScrollAbility = scannedScrolls.Cast<object>().FirstOrDefault(e =>
                (int)e.GetType().GetProperty("Hotbar")!.GetValue(e)! == 5
                && (int)e.GetType().GetProperty("Slot")!.GetValue(e)! == 1);
            if (healScrollAbility is null
                || (string)healScrollAbility.GetType().GetProperty("Name")!.GetValue(healScrollAbility)! != "Scroll of Heal"
                || (uint)healScrollAbility.GetType().GetProperty("ActionDid")!.GetValue(healScrollAbility)! != healScrollItemDid
                || Math.Abs((double)healScrollAbility.GetType().GetProperty("BaseCooldownSeconds")!.GetValue(healScrollAbility)! - 6.0) > 0.01)
            {
                throw new Exception("Scenario K: ScanBuildAbilitiesAsync failed to resolve ItemIid!=0 Heal Scroll via 0x100011AF -> 0x100011CB -> IUInt32Property");
            }

            // 2. Configure priority rotation with hotbar-only entries (ActionDid=0) pointing to Bar 5 Slot 1 & Slot 2,
            //    verify RefreshHotbarDidMap maps ItemIid!=0 shortcuts, hydrates float timer prop on Self, skips CD scroll,
            //    and casts fallback scroll on Bar 5 Slot 2!
            Type scrollQcEntryType = pluginAsm.GetType("VoK.HealersHelper.QuickCastEntry")!;
            object scrollEntry1 = Activator.CreateInstance(scrollQcEntryType, 5, 1, 0u, "Scroll of Heal", 0.0, true)!;
            object scrollEntry2 = Activator.CreateInstance(scrollQcEntryType, 5, 2, 0u, "Scroll of Mass Cure", 0.0, true)!;
            Array scrollPriorityArr = Array.CreateInstance(scrollQcEntryType, 2);
            scrollPriorityArr.SetValue(scrollEntry1, 0);
            scrollPriorityArr.SetValue(scrollEntry2, 1);

            object scrollSettings = getSettingsMethod.Invoke(engine, null)!;
            scrollSettings.GetType().GetProperty("QuickHealPriority")!.SetValue(scrollSettings, scrollPriorityArr);
            engineType.GetMethod("SaveSettings")!.Invoke(engine, new[] { scrollSettings });

            mock.ServerTimestamp = 5000.0;
            mock.Self.FloatProps[healScrollTimerPropId] = 5006.5f; // Float timer value in server time!
            mock.Self.IntProps[fallbackScrollTimerPropId] = 4990;  // Expired int timer value in server time!
            mock.Tank.HitPoints = 40;
            mock.Tank.MaxHitPoints = 200;
            mock.Tank.LifeStateValue = mock.LifeStateAlive;
            mock.Tank.PositiveHealingMultiplier = 1.0f;
            mock.Tank.Position = new Vector3(5f, 0f, 0f);
            mock.Self.Position = new Vector3(0f, 0f, 0f);
            mock.InvokeHotbarCalls.Clear();
            mock.SelfUpdatePropertiesCalls.Clear();

            // Force hotbar map refresh & tick to hydrate scroll cooldown timer properties.
            engineType.GetField("_lastHotbarMapRefreshAt", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(engine, double.NegativeInfinity);
            await (Task)tickOnce.Invoke(engine, null)!;

            bool hydratedScrollTimer = mock.SelfUpdatePropertiesCalls.Any(arr => arr.Contains(healScrollTimerPropId));
            if (!hydratedScrollTimer)
                throw new Exception("Scenario K: Heal Scroll cooldown timer prop (0x20007401) was NOT hydrated on Self for ItemIid!=0 hotbar shortcut");

            object[] qcScrollArgs = [null!];
            bool scrollCastOk = (bool)engineType.GetMethod("QuickCastCriticalNow")!.Invoke(engine, qcScrollArgs)!;
            if (!scrollCastOk || mock.InvokeHotbarCalls.Count != 1 || mock.InvokeHotbarCalls[0].Bar != 4 || mock.InvokeHotbarCalls[0].Slot != 1)
                throw new Exception($"Scenario K: Expected scroll #1 (float server CD) to be skipped and fallback scroll #2 (Bar 5 Slot 2) cast; ok={scrollCastOk}, calls={mock.InvokeHotbarCalls.Count}, summary='{qcScrollArgs[0]}'");

            // 3. OnHotbarUsage for ItemIid!=0 scroll with hydratable server timer applies short 0.25s debounce (no fake 6s lockout),
            //    while non-server-timer scroll uses BaseCooldownSeconds!
            mock.Self.FloatProps[healScrollTimerPropId] = 4990.0f;
            await (Task)tickOnce.Invoke(engine, null)!;
            await mock.RaiseHotbarUsageAsync(bar0: 4, slot0: 0, refDid: healScrollItemDid, itemIid: 0x99000001UL, shortcutType: 2);
            object scrollReadySnap = engineType.GetMethod("GetQuickCastReadinessSnapshot", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.Invoke(engine, null)!;
            Array scrollHealReadinessArr = (Array)scrollReadySnap.GetType().GetProperty("HealReadiness")!.GetValue(scrollReadySnap)!;
            object scroll1Readiness = scrollHealReadinessArr.GetValue(0)!;
            string scroll1State = scroll1Readiness.GetType().GetProperty("State")!.GetValue(scroll1Readiness)!.ToString()!;
            double scroll1Rem = (double)scroll1Readiness.GetType().GetProperty("CooldownRemainingSeconds")!.GetValue(scroll1Readiness)!;
            if (scroll1State != "OnCooldown" || scroll1Rem > 0.30)
                throw new Exception($"Scenario K: Expected short <=0.25s debounce on server-timer scroll (state={scroll1State}, rem={scroll1Rem:0.00}s)");

            // 4. Verify DynamicTextFitter is compiled cleanly into DH5 assembly and enforces anti-jitter scaling.
            Type fitterType = pluginAsm.GetType("VoK.HealersHelper.DynamicTextFitter")!;
            object dh5Fitter = Activator.CreateInstance(fitterType)!;
            MethodInfo computeScaleMethod = fitterType.GetMethod("ComputeScale")!;
            float s1 = (float)computeScaleMethod.Invoke(dh5Fitter, new object[] { "dh5.row", 200f, 16f, 150f, 24f, 0.58f })!;
            float s2 = (float)computeScaleMethod.Invoke(dh5Fitter, new object[] { "dh5.row", 200f, 16f, 155f, 24f, 0.58f })!;
            if (Math.Abs(s1 - 0.75f) > 0.001f || Math.Abs(s2 - 0.75f) > 0.001f)
                throw new Exception($"Scenario K: DH5 DynamicTextFitter hysteresis mismatch ({s1} -> {s2})");

            Console.WriteLine("PASS Scenario K: DH5 Item/Scroll (ItemIid!=0) hotbar cooldowns, 0x100011AF Spell hop, IUInt32Property fallback, float/int timer props, and DynamicTextFitter");

            // Scenario M: v1.6.3 6-Deliverable End-to-End Smoke
            //   (1) RaidHudEnabled default + SetRaidHudEnabled(false) X-close persistence
            //   (2) ResolveEntryDisplayName for empty-Name hotbar entries
            //   (3) Mid-session empty GetSpellbooks() -> ICharacter trained spells + Feat GrantedSpell + active SLA preservation
            //       + IsHarmful healing/raise visibility + 0x0000011C IStringInfoProperty Res Scroll name
            //   (4) Res Scroll Inventory_CanBeEquipped == 1 1-click equip+auto-cast follow-up without premature lockout
            //   (5) Per-spell Metamagics owned masking + backward Bar 20 Slot 10 auto-bind + PinActionToFreeHotbarSlot
            //   (6) Positive / Negative (Undead) / Repair (Construct) Heal Channel routing!
            const uint trainedHealSpellDid = 0x75000001u;
            const uint trainedHarmSpellDid = 0x75000002u;
            const uint trainedReconstructDid = 0x75000003u;
            const uint fireballHarmfulDid = 0x75000004u;
            const uint activeCocoonSlaDid = 0x75000010u;
            const uint cocoonGrantedSpellDid = 0x75000011u;
            const uint cocoonMasterDid = 0x75000012u;
            const uint resScrollDid = 0x70005368u;
            const uint resScrollUsageDid = 0x70002E22u;
            const uint resScrollTimerProp = 0x10001EF0u;

            mock.RegisterWeenie(trainedHealSpellDid, "Curative Admixture: Heal", new Dictionary<uint, object>
            {
                [0x10001AE6u] = true,
                [0x1000204Cu] = 0x081Eu, // Empower|EmpH|Max|Quicken|Accelerate
                [0x10001DCBu] = 6.0
            });
            mock.RegisterWeenie(trainedHarmSpellDid, "Harm", new Dictionary<uint, object>
            {
                [0x10001AE6u] = true,
                [0x1000275Cu] = true, // IsHarmful == 1!
                [0x10001DCBu] = 4.0
            });
            mock.RegisterWeenie(trainedReconstructDid, "Reconstruct", new Dictionary<uint, object>
            {
                [0x10001AE6u] = true,
                [0x10001DCBu] = 5.0
            });
            mock.RegisterWeenie(fireballHarmfulDid, "Fireball", new Dictionary<uint, object>
            {
                [0x10001AE6u] = true,
                [0x1000275Cu] = true, // Offensive harmful spell -> MUST stay hidden under Non-Harmful Only!
                [0x10001DCBu] = 3.0
            });
            // Active SLA Feat (IsActive==true) -> GrantedSpell (0x1000354D) -> Spell_Master (0x100011CB) with 0x1000204C!
            mock.RegisterWeenie(activeCocoonSlaDid, "Rejuvenation Cocoon", new Dictionary<uint, object>
            {
                [0x10001AE6u] = true,
                [0x10003BE4u] = 12,
                [0x1000354Du] = cocoonGrantedSpellDid,
                [0x10001DCBu] = 12.0
            });
            mock.RegisterWeenie(cocoonGrantedSpellDid, "Rejuvenation Cocoon", new Dictionary<uint, object>
            {
                [0x100011CBu] = cocoonMasterDid
            });
            mock.RegisterWeenie(cocoonMasterDid, "Cocoon Master", new Dictionary<uint, object>
            {
                [0x1000204Cu] = 0x001Fu
            });
            // Scroll of Raise Dead with empty props.Name, real name ONLY in 0x0000011C IStringInfoProperty,
            // Inventory_CanBeEquipped (0x100019FC) == true, UsageActionDid -> 0x10001EF0 (6.0s)!
            mock.RegisterWeenie(resScrollDid, "", new Dictionary<uint, object>
            {
                [0x0000011Cu] = "Scroll of Raise Dead",
                [0x100019FCu] = true,
                [0x10001AE9u] = resScrollUsageDid
            });
            mock.RegisterWeenie(resScrollUsageDid, "", new Dictionary<uint, object>
            {
                [0x10001DC6u] = resScrollTimerProp,
                [0x10001DCBu] = 6.0,
                [0x10000FC0u] = true // Effect_CanBeAppliedToTheDead
            });

            // (M1) Empty GetSpellbooks() -> ICharacter.Properties trained spells + Res Scroll 0x0000011C name + active SLA + IsHarmful filter!
            mock.PreparedSpellDids.Clear();
            mock.KnownSpellDids.Clear();
            mock.CharacterTrainedSpellDids.AddRange([trainedHealSpellDid, trainedHarmSpellDid, trainedReconstructDid, fireballHarmfulDid]);
            mock.CharacterBuildFeatDids.Add(activeCocoonSlaDid);
            mock.HotbarSlots.Add(new MockHotbarSlot(Bar0: 3, Slot0: 0, RefDid: trainedHealSpellDid, ItemIid: 0, ShortcutType: 1));
            mock.HotbarSlots.Add(new MockHotbarSlot(Bar0: 5, Slot0: 0, RefDid: resScrollDid, ItemIid: 0x99000099UL, ShortcutType: 2));

            object cocoonMeta = resolveMetaMethod.Invoke(engine, new object[] { activeCocoonSlaDid })!;
            if ((uint)cocoonMeta.GetType().GetProperty("ResolvedActionDid")!.GetValue(cocoonMeta)! != activeCocoonSlaDid
                || (int)cocoonMeta.GetType().GetProperty("SpCost")!.GetValue(cocoonMeta)! != 12
                || (ushort)cocoonMeta.GetType().GetProperty("AllowedMetamagicMask")!.GetValue(cocoonMeta)! != 0x001Fu)
            {
                throw new Exception("Scenario M: Active SLA Feat must keep outer Feat DID & SpCost while harvesting AllowedMetamagicMask via 0x1000354D -> 0x100011CB");
            }

            Array scannedM = (Array)(await InvokeGenericTaskAsObjectAsync(scanBuildMethod, engine))!;
            var scannedMList = scannedM.Cast<object>().ToList();
            bool hasResScrollName = scannedMList.Any(e => (string)e.GetType().GetProperty("Name")!.GetValue(e)! == "Scroll of Raise Dead");
            bool hasTrainedHarm = scannedMList.Any(e => (uint)e.GetType().GetProperty("ActionDid")!.GetValue(e)! == trainedHarmSpellDid);
            if (!hasResScrollName || !hasTrainedHarm)
                throw new Exception($"Scenario M: ScanBuildAbilitiesAsync missing Res Scroll ({hasResScrollName}) or ICharacter trained Harm ({hasTrainedHarm})");

            // ScanKnownSpellsAsync also harvests ICharacter trained spells when GetSpellbooks() is empty!
            MethodInfo scanKnownAsync = engineType.GetMethod("ScanKnownSpellsAsync", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
            Array knownM = (Array)(await InvokeGenericTaskAsObjectAsync(scanKnownAsync, engine))!;
            if (!knownM.Cast<object>().Any(k => (uint)k.GetType().GetProperty("Did")!.GetValue(k)! == trainedHealSpellDid))
                throw new Exception("Scenario M: ScanKnownSpellsAsync did not harvest trained spells from ICharacter.Properties when GetSpellbooks() was empty");

            // Non-Harmful Only filter keeps Harm (IsHarmful==1, healing-relevant) while hiding Fireball (IsHarmful==1, offensive)!
            MethodInfo filterAbilitiesMethod = engineType.GetMethod("FilterBuildAbilities", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
            Array filteredNonHarm = (Array)filterAbilitiesMethod.Invoke(null, new object?[] { scannedM, "", 0, true })!;
            var filteredNames = filteredNonHarm.Cast<object>().Select(e => (string)e.GetType().GetProperty("Name")!.GetValue(e)!).ToList();
            if (!filteredNames.Contains("Harm") || filteredNames.Contains("Fireball"))
                throw new Exception($"Scenario M: Non-Harmful filter must KEEP Harm and HIDE Fireball (got Harm={filteredNames.Contains("Harm")}, Fireball={filteredNames.Contains("Fireball")})");

            // (M2) ResolveEntryDisplayName for bare manual hotbar entry (empty Name) returns "Curative Admixture: Heal (B4:S1)"!
            object bareBar4Slot1 = Activator.CreateInstance(scrollQcEntryType, 4, 1, 0u, "", 0.0, true)!;
            string liveDisplayName = (string)engineType.GetMethod("ResolveEntryDisplayName", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.Invoke(engine, new[] { bareBar4Slot1 })!;
            if (liveDisplayName != "Curative Admixture: Heal (B4:S1)")
                throw new Exception($"Scenario M: ResolveEntryDisplayName expected 'Curative Admixture: Heal (B4:S1)', got '{liveDisplayName}'");

            // (M3) Res Scroll equip+cast follow-up without premature raise lockout!
            engineType.GetProperty("FollowUpEquipCastDelayMs", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.SetValue(engine, 30);
            object resScrollEntry = Activator.CreateInstance(scrollQcEntryType, 6, 1, 0u, "Scroll of Raise Dead", 0.0, true)!;
            Array raiseArr = Array.CreateInstance(scrollQcEntryType, 1);
            raiseArr.SetValue(resScrollEntry, 0);
            object resSettings = getSettingsMethod.Invoke(engine, null)!;
            resSettings.GetType().GetProperty("QuickRaisePriority")!.SetValue(resSettings, raiseArr);
            engineType.GetMethod("SaveSettings")!.Invoke(engine, new[] { resSettings });

            mock.Wizard.HitPoints = -50;
            mock.Wizard.MaxHitPoints = 200;
            mock.Wizard.LifeStateValue = mock.LifeStateDead;
            mock.Wizard.ResurrectWarded = 0;
            mock.Wizard.Position = new Vector3(4f, 0f, 0f);
            mock.SetPartyMembers([mock.Wizard]);
            mock.Self.DoubleProps[resScrollTimerProp] = 0.0;
            mock.InvokeHotbarCalls.Clear();
            await (Task)tickOnce.Invoke(engine, null)!;

            object[] resArgs = [null!];
            bool resPress1 = (bool)engineType.GetMethod("QuickCastCriticalNow")!.Invoke(engine, resArgs)!;
            bool lockedImmediately = (bool)engineType.GetMethod("IsRaiseLockedOut", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.Invoke(engine, new object[] { mock.Wizard.Id })!;
            if (!resPress1 || mock.InvokeHotbarCalls.Count != 1 || lockedImmediately)
                throw new Exception($"Scenario M: Res Scroll press #1 must equip cleanly without premature lockout (ok={resPress1}, calls={mock.InvokeHotbarCalls.Count}, locked={lockedImmediately})");

            // Wait for 30ms follow-up cast to fire cleanly!
            for (int w = 0; w < 20 && mock.InvokeHotbarCalls.Count < 2; w++)
                await Task.Delay(15);
            if (mock.InvokeHotbarCalls.Count != 2 || mock.InvokeHotbarCalls[1] != (5u, 0u, mock.Wizard.Id))
                throw new Exception($"Scenario M: Res Scroll auto follow-up did not cast cleanly after equip (calls={mock.InvokeHotbarCalls.Count})");

            // Already-equipped Res Scroll guard: when Press #1 immediately triggers 0x10001EF0 server cooldown,
            // the 30ms follow-up MUST NOT double-cast InvokeHotbar!
            await Task.Delay(280); // let 0.25s dispatch debounce expire
            mock.Self.DoubleProps[resScrollTimerProp] = 0.0;
            await (Task)tickOnce.Invoke(engine, null)!;
            mock.InvokeHotbarCalls.Clear();
            object[] resAlreadyEqArgs = [null!];
            bool resAlreadyEqPress1 = (bool)engineType.GetMethod("QuickCastCriticalNow")!.Invoke(engine, resAlreadyEqArgs)!;
            mock.Self.DoubleProps[resScrollTimerProp] = mock.ServerTimestamp + 6.0; // server scroll CD triggered on press #1!
            await Task.Delay(80);
            if (!resAlreadyEqPress1 || mock.InvokeHotbarCalls.Count != 1)
                throw new Exception($"Scenario M: Already-equipped Res Scroll must NOT double-cast when 0x10001EF0 is active (ok={resAlreadyEqPress1}, calls={mock.InvokeHotbarCalls.Count})");

            // (M4) Per-spell Metamagics on Direct Action: owned masking + backward Bar 20 Slot 10 auto-bind + PinActionToFreeHotbarSlot!
            mock.Self.IntProps[0x1000203Eu] = 1; // Quicken owned
            mock.Self.IntProps[0x1000BED2u] = 1; // Accelerate owned
            mock.Self.IntProps[0x10002043u] = 0; // Maximize NOT owned!
            object mmDirectHeal = Activator.CreateInstance(scrollQcEntryType, 0, 0, trainedHealSpellDid, "Curative Admixture: Heal", 0.0, true)!;
            scrollQcEntryType.GetProperty("MetamagicsOn")!.SetValue(mmDirectHeal, (ushort)0x0818); // Quicken(0x10)|Maximize(0x08)|Accelerate(0x800)
            object negHarmEntry = Activator.CreateInstance(scrollQcEntryType, 0, 0, trainedHarmSpellDid, "Harm", 0.0, true)!;
            object repReconEntry = Activator.CreateInstance(scrollQcEntryType, 0, 0, trainedReconstructDid, "Reconstruct", 0.0, true)!;
            Array multiHealArr = Array.CreateInstance(scrollQcEntryType, 3);
            multiHealArr.SetValue(mmDirectHeal, 0);
            multiHealArr.SetValue(negHarmEntry, 1);
            multiHealArr.SetValue(repReconEntry, 2);

            object mSettings = getSettingsMethod.Invoke(engine, null)!;
            mSettings.GetType().GetProperty("QuickHealPriority")!.SetValue(mSettings, multiHealArr);
            engineType.GetMethod("SaveSettings")!.Invoke(engine, new[] { mSettings });

            var livingAlly = new MockActor { Id = 0x0200000000000051UL, Name = "LivingAlly", HitPoints = 40, MaxHitPoints = 200, LifeStateValue = mock.LifeStateAlive, PositiveHealingMultiplier = 1f, NegativeHealingMultiplier = 1f, RepairHealingMultiplier = 0f, CreatureGenus = 0x200000UL, Position = new Vector3(5f, 0f, 0f) };
            var undeadAlly = new MockActor { Id = 0x0200000000000052UL, Name = "UndeadLich", HitPoints = 40, MaxHitPoints = 200, LifeStateValue = mock.LifeStateAlive, PositiveHealingMultiplier = 0f, NegativeHealingMultiplier = -1f, RepairHealingMultiplier = 0f, CreatureGenus = 0x400UL, Position = new Vector3(5f, 0f, 0f) };
            var warforgedAlly = new MockActor { Id = 0x0200000000000053UL, Name = "Bladeforged", HitPoints = 40, MaxHitPoints = 200, LifeStateValue = mock.LifeStateAlive, PositiveHealingMultiplier = 0f, NegativeHealingMultiplier = 1f, RepairHealingMultiplier = 1f, CreatureGenus = 0x800000000UL, Position = new Vector3(5f, 0f, 0f) };

            mock.SetPartyMembers([livingAlly, undeadAlly, warforgedAlly]);
            await (Task)tickOnce.Invoke(engine, null)!;

            // Cast on LivingAlly -> Direct Action with metamagics auto-binds Bar 20 Slot 10 (19, 9) with ONLY owned bits (0x0810) and invokes hotbar!
            mock.SetHotbarShortcutCalls.Clear();
            mock.InvokeHotbarCalls.Clear();
            mock.InvokeActionCalls.Clear();
            Array currentMembers = (Array)engineType.GetMethod("GetMembers")!.Invoke(engine, null)!;
            object snapLiving = currentMembers.Cast<object>().First(m => (ulong)m.GetType().GetProperty("Id")!.GetValue(m)! == livingAlly.Id);
            object snapUndead = currentMembers.Cast<object>().First(m => (ulong)m.GetType().GetProperty("Id")!.GetValue(m)! == undeadAlly.Id);
            object snapWarforged = currentMembers.Cast<object>().First(m => (ulong)m.GetType().GetProperty("Id")!.GetValue(m)! == warforgedAlly.Id);
            MethodInfo qcMemberM = engineType.GetMethod("QuickCastOnMember")!;

            object[] livingCallArgs = [snapLiving, null!];
            bool livingOk = (bool)qcMemberM.Invoke(engine, livingCallArgs)!;
            if (!livingOk
                || mock.SetHotbarShortcutCalls.Count != 1
                || mock.SetHotbarShortcutCalls[0] != (19u, 9u, 1u, trainedHealSpellDid, (ushort)0x0810, (ushort)0)
                || mock.InvokeHotbarCalls.Count != 1
                || mock.InvokeHotbarCalls[0] != (19u, 9u, livingAlly.Id))
            {
                throw new Exception($"Scenario M: Direct-action metamagic auto-bind failed (ok={livingOk}, setCalls={mock.SetHotbarShortcutCalls.Count}, hbCalls={mock.InvokeHotbarCalls.Count}, summary='{livingCallArgs[1]}')");
            }

            // Cast on UndeadLich -> skips Positive Heal, casts Negative Harm via InvokeAction!
            mock.InvokeActionCalls.Clear();
            object[] undeadCallArgs = [snapUndead, null!];
            bool undeadOk = (bool)qcMemberM.Invoke(engine, undeadCallArgs)!;
            if (!undeadOk || mock.InvokeActionCalls.Count != 1 || mock.InvokeActionCalls[0] != (trainedHarmSpellDid, undeadAlly.Id))
                throw new Exception($"Scenario M: Undead ally should route to Harm (ok={undeadOk}, actions={mock.InvokeActionCalls.Count}, summary='{undeadCallArgs[1]}')");

            // Cast on Bladeforged -> skips Positive Heal & Negative Harm, casts Repair Reconstruct!
            mock.InvokeActionCalls.Clear();
            object[] wfCallArgs = [snapWarforged, null!];
            bool wfOk = (bool)qcMemberM.Invoke(engine, wfCallArgs)!;
            if (!wfOk || mock.InvokeActionCalls.Count != 1 || mock.InvokeActionCalls[0] != (trainedReconstructDid, warforgedAlly.Id))
                throw new Exception($"Scenario M: Construct ally should route to Reconstruct (ok={wfOk}, actions={mock.InvokeActionCalls.Count}, summary='{wfCallArgs[1]}')");

            // SetRaidHudEnabled(false) (X close button) persists false with schema v1!
            engineType.GetMethod("SetRaidHudEnabled")!.Invoke(engine, new object[] { false });
            bool raidClosedPersisted = await WaitForJsonConditionAsync(
                charProfilePath,
                root => root.GetProperty("RaidHudEnabled").GetBoolean() == false
                    && root.GetProperty("RaidHudDefaultSchemaVersion").GetInt32() == 1);
            if (!raidClosedPersisted)
            {
                throw new Exception("Scenario M: SetRaidHudEnabled(false) did not persist RaidHudEnabled=false + schema v1");
            }
            Console.WriteLine("PASS Scenario M: Raid HUD X-close persistence, live empty-name display, ICharacter spell harvest + IsHarmful heal keep + 0x0000011C Res Scroll equip+cast, per-spell Metamagics auto-bind, & Pos/Neg/Rep channel routing");

            // Scenario N: v1.7.1 Blind Runtime Checks:
            //   (N1) Hotbar ItemIid > 0 && ReferenceDid == 0 item/scroll/wand/clicky resolution, steady-state
            //        0x10001AE9 cooldown timer hydration without manual Scan, charge/quantity/deleted skip to backup,
            //        and ScanBuildAbilitiesAsync real name + Non-Harmful Only + "scroll"/"raise"/"heal" search!
            //   (N2) Multi-selector spells (0x100011AD Spell_Array -> 0x10002CB2 Spell_Choice_Array -> 0x100011CB
            //        and 0x10002CB1 Spell_Selector -> 0x100011CB) resolve CooldownTimerPropIds & BaseCooldownSeconds!
            //   (N3) Passive self-cast UpdateAsync cooldown timer learning discovers & enforces timers for
            //        abilities with 0 static .dat timers (both Quick-Cast dispatch & manual OnHotbarUsage) while
            //        ignoring pre-existing unrelated active cooldown timers!
            const ulong scrollRaiseItemIid = 0x88000001UL;
            const ulong wandHealItemIid = 0x88000002UL;
            const ulong scrollHealItemIid = 0x88000003UL;
            const uint nScrollRaiseWeenieDid = 0x76005368u; // Intentionally NOT registered in _weenies to test WeeniePropertyCollection!
            const uint nScrollRaiseUsageDid = 0x76002E22u;
            const uint nWandWeenieDid = 0x76009001u;
            const uint nWandUsageDid = 0x76009002u;
            const uint nScrollHealWeenieDid = 0x76009003u;
            const uint nWandTimerProp = 0x10001EF2u;
            const uint nBackupHealDid = 0x76009099u;
            const uint nBackupRaiseDid = 0x76009098u;

            mock.RegisterWeenie(nScrollRaiseUsageDid, "", new Dictionary<uint, object>
            {
                [0x10001DC6u] = resScrollTimerProp,
                [0x10001DCCu] = 6.0,
                [0x10000FC0u] = true // Effect_CanBeAppliedToTheDead
            });
            mock.RegisterWeenie(nWandUsageDid, "", new Dictionary<uint, object>
            {
                [0x10001DC6u] = nWandTimerProp,
                [0x10001DCCu] = 1.5
            });
            mock.RegisterWeenie(nBackupHealDid, "Backup Heal", new Dictionary<uint, object>
            {
                [0x10001AE6u] = true,
                [0x10001DCBu] = 2.0
            });
            mock.RegisterWeenie(nBackupRaiseDid, "Backup Raise", new Dictionary<uint, object>
            {
                [0x10001AE6u] = true,
                [0x10000FC0u] = true,
                [0x10001DCBu] = 3.0
            });

            var scrollRaiseItem = new MockItemEntity
            {
                Id = scrollRaiseItemIid,
                WeenieId = nScrollRaiseWeenieDid,
                WeenieName = "Fallback Raise Name",
                Name = "Scroll Entity",
                WeenieProps = new Dictionary<uint, object>
                {
                    [0x0000011Cu] = "Scroll of Raise Dead",
                    [0x100019FCu] = true,
                    [0x10001AE9u] = nScrollRaiseUsageDid
                },
                InstanceIntProps = new Dictionary<uint, int>
                {
                    [0x10000026u] = 4 // Inventory_Quantity = 4
                }
            };
            var wandHealItem = new MockItemEntity
            {
                Id = wandHealItemIid,
                WeenieId = nWandWeenieDid,
                WeenieName = "Wand of Cure Serious Wounds",
                Name = "Wand of Cure Serious Wounds",
                WeenieProps = new Dictionary<uint, object>
                {
                    [0x10001AE9u] = nWandUsageDid
                },
                InstanceIntProps = new Dictionary<uint, int>
                {
                    [0x100018E4u] = 2,  // Charges = 2
                    [0x100018ECu] = 50  // MaxCharges = 50
                }
            };
            var scrollHealItem = new MockItemEntity
            {
                Id = scrollHealItemIid,
                WeenieId = nScrollHealWeenieDid,
                WeenieName = "Scroll of Heal",
                Name = "Scroll of Heal",
                WeenieProps = new Dictionary<uint, object>
                {
                    [0x0000011Cu] = "Scroll of Heal",
                    [0x10001AE9u] = nScrollRaiseUsageDid
                },
                InstanceIntProps = new Dictionary<uint, int>
                {
                    [0x10000026u] = 5 // Inventory_Quantity = 5
                }
            };
            mock.RegisterItemEntity(scrollRaiseItem);
            mock.RegisterItemEntity(wandHealItem);
            mock.RegisterItemEntity(scrollHealItem);

            // Place all 3 inventory items on Bar 7 with ReferenceDid == 0 && ItemIid > 0 (ShortcutType == 2)!
            mock.HotbarSlots.Clear();
            mock.HotbarSlots.Add(new MockHotbarSlot(Bar0: 6, Slot0: 0, RefDid: 0u, ItemIid: scrollRaiseItemIid, ShortcutType: 2)); // B7S1 Scroll of Raise Dead
            mock.HotbarSlots.Add(new MockHotbarSlot(Bar0: 6, Slot0: 1, RefDid: 0u, ItemIid: wandHealItemIid, ShortcutType: 2));    // B7S2 Wand of Cure Serious Wounds
            mock.HotbarSlots.Add(new MockHotbarSlot(Bar0: 6, Slot0: 2, RefDid: 0u, ItemIid: scrollHealItemIid, ShortcutType: 2));  // B7S3 Scroll of Heal
            mock.HotbarSlots.Add(new MockHotbarSlot(Bar0: 6, Slot0: 3, RefDid: nBackupRaiseDid, ItemIid: 0UL, ShortcutType: 1));   // B7S4 Backup Raise
            mock.HotbarSlots.Add(new MockHotbarSlot(Bar0: 6, Slot0: 4, RefDid: nBackupHealDid, ItemIid: 0UL, ShortcutType: 1));    // B7S5 Backup Heal

            // Configure Quick-Heal & Quick-Raise rotations with empty Names & ActionDid=0 WITHOUT calling ScanBuildAbilitiesAsync!
            Array nHealArr = Array.CreateInstance(scrollQcEntryType, 3);
            nHealArr.SetValue(Activator.CreateInstance(scrollQcEntryType, 7, 2, 0u, "", 0.0, true), 0); // B7S2 Wand
            nHealArr.SetValue(Activator.CreateInstance(scrollQcEntryType, 7, 3, 0u, "", 0.0, true), 1); // B7S3 Scroll of Heal
            nHealArr.SetValue(Activator.CreateInstance(scrollQcEntryType, 7, 5, 0u, "Backup Heal", 0.0, true), 2);
            Array nRaiseArr = Array.CreateInstance(scrollQcEntryType, 2);
            nRaiseArr.SetValue(Activator.CreateInstance(scrollQcEntryType, 7, 1, 0u, "", 0.0, true), 0); // B7S1 Scroll of Raise Dead
            nRaiseArr.SetValue(Activator.CreateInstance(scrollQcEntryType, 7, 4, 0u, "Backup Raise", 0.0, true), 1);

            object nSettings = getSettingsMethod.Invoke(engine, null)!;
            nSettings.GetType().GetProperty("QuickHealPriority")!.SetValue(nSettings, nHealArr);
            nSettings.GetType().GetProperty("QuickRaisePriority")!.SetValue(nSettings, nRaiseArr);
            saveSettingsMethod.Invoke(engine, new[] { nSettings });

            var nInjured = new MockActor { Id = 0x0200000000000501UL, Name = "ScrollTarget", HitPoints = 50, MaxHitPoints = 300, LifeStateValue = mock.LifeStateAlive, PositiveHealingMultiplier = 1f, Position = new Vector3(5f, 0f, 0f) };
            mock.SetPartyMembers([nInjured]);
            mock.ServerTimestamp = 2000.0;
            mock.Self.DoubleProps[resScrollTimerProp] = 0.0;
            mock.Self.DoubleProps[nWandTimerProp] = 0.0;
            mock.SelfUpdatePropertiesCalls.Clear();
            scrollRaiseItem.UpdatePropertiesCalls.Clear();
            wandHealItem.UpdatePropertiesCalls.Clear();
            scrollHealItem.UpdatePropertiesCalls.Clear();

            // Run steady-state tick WITHOUT ever calling ScanBuildAbilitiesAsync!
            await (Task)tickOnce.Invoke(engine, null)!;

            if (mock.SelfUpdatePropertiesCalls.Count != 1
                || !mock.SelfUpdatePropertiesCalls[0].Contains(resScrollTimerProp)
                || !mock.SelfUpdatePropertiesCalls[0].Contains(nWandTimerProp))
            {
                throw new Exception($"Scenario N1: Steady-state tick without Scan did not resolve & hydrate 0x10001AE9 scroll/wand cooldown timers on Self (calls={mock.SelfUpdatePropertiesCalls.Count})");
            }
            if (wandHealItem.UpdatePropertiesCalls.Count != 1
                || !wandHealItem.UpdatePropertiesCalls[0].Contains(0x10000026u)
                || !wandHealItem.UpdatePropertiesCalls[0].Contains(0x100018E4u)
                || !wandHealItem.UpdatePropertiesCalls[0].Contains(0x100018ECu))
            {
                throw new Exception("Scenario N1: Steady-state tick did not hydrate item charge/quantity props [0x10000026, 0x100018E4, 0x100018EC]");
            }

            MethodInfo resolveDisplayNameMethod = engineType.GetMethod("ResolveEntryDisplayName", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
            string nScrollDisplayName = (string)resolveDisplayNameMethod.Invoke(engine, [nRaiseArr.GetValue(0)!])!;
            if (nScrollDisplayName != "Scroll of Raise Dead (B7:S1)")
                throw new Exception($"Scenario N1: Expected 'Scroll of Raise Dead (B7:S1)' from ItemIid without Scan, got '{nScrollDisplayName}'");

            object nReadySnap = getReadinessMethod.Invoke(engine, null)!;
            Array nHealReadiness = (Array)nReadySnap.GetType().GetProperty("HealReadiness")!.GetValue(nReadySnap)!;
            string wandBadge = (string)nHealReadiness.GetValue(0)!.GetType().GetMethod("FormatBadge")!.Invoke(nHealReadiness.GetValue(0), null)!;
            string scrollHealBadge = (string)nHealReadiness.GetValue(1)!.GetType().GetMethod("FormatBadge")!.Invoke(nHealReadiness.GetValue(1), null)!;
            if (wandBadge != "READY (2)" || scrollHealBadge != "READY (5)")
                throw new Exception($"Scenario N1: Expected item badges 'READY (2)' and 'READY (5)', got '{wandBadge}' / '{scrollHealBadge}'");

            // Deplete BOTH Wand (Charges == 0) AND Scroll of Heal (Inventory_Quantity == 0) -> Quick-Heal must skip to #3 Backup Heal (B7S5)!
            wandHealItem.InstanceIntProps[0x100018E4u] = 0;
            scrollHealItem.InstanceIntProps[0x10000026u] = 0;
            await (Task)tickOnce.Invoke(engine, null)!;
            mock.InvokeHotbarCalls.Clear();
            await mock.InvokeChatCommandAsync("hh", "heal");
            if (mock.InvokeHotbarCalls.Count != 1 || mock.InvokeHotbarCalls[0] != (6u, 4u, nInjured.Id))
                throw new Exception($"Scenario N1: Depleted Wand (Charges=0) & Scroll (Quantity=0) must fall through to #3 Backup Heal (B7S5), got: {string.Join(", ", mock.InvokeHotbarCalls)}");

            // Mark Scroll of Raise Dead entity IsDeleted=true -> Dead ally Quick-Raise must skip #1 B7S1 and cast #2 Backup Raise (B7S4)!
            var nDead = new MockActor { Id = 0x0200000000000502UL, Name = "DeadScrollTarget", HitPoints = -50, MaxHitPoints = 300, LifeStateValue = mock.LifeStateDead, ResurrectWarded = 0, Position = new Vector3(5f, 0f, 0f) };
            mock.SetPartyMembers([nDead]);
            scrollRaiseItem.IsDeleted = true;
            await (Task)tickOnce.Invoke(engine, null)!;
            mock.InvokeHotbarCalls.Clear();
            await mock.InvokeChatCommandAsync("hh", "heal");
            if (mock.InvokeHotbarCalls.Count != 1 || mock.InvokeHotbarCalls[0] != (6u, 3u, nDead.Id))
                throw new Exception($"Scenario N1: Deleted Scroll of Raise Dead entity must fall through to #2 Backup Raise (B7S4), got: {string.Join(", ", mock.InvokeHotbarCalls)}");

            // ScanBuildAbilitiesAsync with ItemIid > 0 && ReferenceDid == 0 resolves real item names & passes Non-Harmful + "scroll"/"raise"/"heal" searches!
            scrollRaiseItem.IsDeleted = false;
            Array scannedN = (Array)(await InvokeGenericTaskAsObjectAsync(scanBuildMethod, engine))!;
            var scannedNList = scannedN.Cast<object>().ToList();
            bool hasNoGenericHotbarItem = !scannedNList.Any(e => ((string)e.GetType().GetProperty("Name")!.GetValue(e)!).StartsWith("Hotbar Item (B7", StringComparison.Ordinal));
            Array scrollSearch = (Array)filterAbilitiesMethod.Invoke(null, [scannedN, "scroll", 0, true])!;
            Array raiseSearch = (Array)filterAbilitiesMethod.Invoke(null, [scannedN, "raise", 0, true])!;
            Array healScrollSearch = (Array)filterAbilitiesMethod.Invoke(null, [scannedN, "scroll heal", 0, true])!;
            var scrollSearchNames = scrollSearch.Cast<object>().Select(e => (string)e.GetType().GetProperty("Name")!.GetValue(e)!).ToList();
            if (!hasNoGenericHotbarItem
                || !scrollSearchNames.Contains("Scroll of Raise Dead")
                || !scrollSearchNames.Contains("Scroll of Heal")
                || raiseSearch.Length < 1
                || healScrollSearch.Length < 1)
            {
                throw new Exception($"Scenario N1: ScanBuildAbilitiesAsync ItemIid resolution failed (noGeneric={hasNoGenericHotbarItem}, scrollNames=[{string.Join(", ", scrollSearchNames)}])");
            }

            // (N1b) Critical checks:
            //   1. Un-stacked equippable gear clicky lacking 0x10000026 (null) & 0x100018E4 (null) (even with static
            //      Weenie template MaxCharges=0 / Quantity=0) MUST be Ready (RemainingCharges == null, "READY"), NOT 0 CHG!
            //   2. Transient null GetEntityAsync(itemIid) on tick 1 must NOT permanently negative-cache 0u!
            //   3. Moving a DIFFERENT wand/scroll into the SAME (Bar, Slot) via OnHotbarChange immediately clears stale
            //      0 CHG and updates _hotbarDidMap[(bar, slot)] + charges + cooldown timer to the NEW item!
            const ulong gearClickyIid = 0x88000010UL;
            const ulong freshWandIid = 0x88000011UL;
            const uint gearClickyWeenieDid = 0x76009010u;
            const uint gearClickyUsageDid = 0x76009015u;
            const uint freshWandWeenieDid = 0x76009011u;
            const uint freshWandUsageDid = 0x76009012u;
            const uint freshWandTimerProp = 0x1000DF11u;

            mock.RegisterWeenie(gearClickyUsageDid, "", new Dictionary<uint, object>
            {
                [0x10001AE6u] = true,
                [0x10001DCBu] = 2.0
            });
            mock.RegisterWeenie(freshWandUsageDid, "", new Dictionary<uint, object>
            {
                [0x10001DCAu] = freshWandTimerProp,
                [0x10001DCBu] = 2.5
            });
            var gearClickyItem = new MockItemEntity
            {
                Id = gearClickyIid,
                WeenieId = gearClickyWeenieDid,
                WeenieName = "Cloak of Healing",
                Name = "Cloak of Healing",
                WeenieProps = new Dictionary<uint, object>
                {
                    [0x0000011Cu] = "Cloak of Healing",
                    [0x10001AE9u] = gearClickyUsageDid,
                    [0x100018ECu] = 0, // MaxCharges = 0 (unlimited / non-charge clicky)
                    [0x10000026u] = 0  // Static template 0 must NEVER fool dynamic instance check!
                },
                InstanceIntProps = new Dictionary<uint, int>() // Lacks 0x10000026 & lacks 0x100018E4!
            };
            var freshWandItem = new MockItemEntity
            {
                Id = freshWandIid,
                WeenieId = freshWandWeenieDid,
                WeenieName = "Wand of Heal",
                Name = "Wand of Heal",
                WeenieProps = new Dictionary<uint, object>
                {
                    [0x0000011Cu] = "Wand of Heal",
                    [0x10001AE9u] = freshWandUsageDid
                },
                InstanceIntProps = new Dictionary<uint, int>
                {
                    [0x100018E4u] = 9,
                    [0x100018ECu] = 50
                }
            };
            // Intentionally do NOT register gearClickyItem on tick 1 to simulate transient null GetEntityAsync(itemIid)!
            mock.RegisterItemEntity(freshWandItem);
            mock.HotbarSlots.RemoveAll(s => s.Bar0 == 6 && s.Slot0 == 5);
            mock.HotbarSlots.Add(new MockHotbarSlot(Bar0: 6, Slot0: 5, RefDid: 0u, ItemIid: gearClickyIid, ShortcutType: 2)); // B7S6 Cloak

            // Configure B7S2 with stale ActionDid=nWandWeenieDid (from old depleted wand!) and B7S6 with Cloak!
            Array nSwapHealArr = Array.CreateInstance(scrollQcEntryType, 2);
            nSwapHealArr.SetValue(Activator.CreateInstance(scrollQcEntryType, 7, 6, 0u, "", 0.0, true), 0);               // #1 B7S6 Cloak (transient null tick 1 -> Ready tick 2)
            nSwapHealArr.SetValue(Activator.CreateInstance(scrollQcEntryType, 7, 2, nWandWeenieDid, "", 0.0, true), 1);   // #2 B7S2 (currently depleted wand -> will swap to freshWandIid!)
            object nSwapSettings = getSettingsMethod.Invoke(engine, null)!;
            nSwapSettings.GetType().GetProperty("QuickHealPriority")!.SetValue(nSwapSettings, nSwapHealArr);
            saveSettingsMethod.Invoke(engine, new[] { nSwapSettings });

            mock.SetPartyMembers([nInjured]);
            await (Task)tickOnce.Invoke(engine, null)!; // Tick 1: gearClickyIid returns null transiently!

            // Now gearClickyItem streams in on Tick 2 -> must NOT be negative-cached as 0u, and MUST be Ready (charges == null, "READY")!
            mock.RegisterItemEntity(gearClickyItem);
            await (Task)tickOnce.Invoke(engine, null)!;
            object clickySnap = getReadinessMethod.Invoke(engine, null)!;
            Array clickyHealReady = (Array)clickySnap.GetType().GetProperty("HealReadiness")!.GetValue(clickySnap)!;
            object clickyR0 = clickyHealReady.GetValue(0)!;
            string clickyBadge = (string)clickyR0.GetType().GetMethod("FormatBadge")!.Invoke(clickyR0, null)!;
            int? clickyRemChg = (int?)clickyR0.GetType().GetProperty("RemainingCharges")!.GetValue(clickyR0);
            string clickyDisp = (string)resolveDisplayNameMethod.Invoke(engine, [nSwapHealArr.GetValue(0)!])!;
            string depletedSlot2Badge = (string)clickyHealReady.GetValue(1)!.GetType().GetMethod("FormatBadge")!.Invoke(clickyHealReady.GetValue(1), null)!;
            if (clickyBadge != "READY" || clickyRemChg.HasValue || clickyDisp != "Cloak of Healing (B7:S6)" || depletedSlot2Badge != "0 CHG")
                throw new Exception($"Scenario N1b: Un-stacked clicky / transient-null recovery failed (badge={clickyBadge}, chg={clickyRemChg}, name='{clickyDisp}', b7s2='{depletedSlot2Badge}')");

            // Swap DIFFERENT wand (freshWandIid, 9 charges) into SAME slot B7S2 (Bar0=6, Slot0=1) and fire OnHotbarChange!
            mock.HotbarSlots.RemoveAll(s => s.Bar0 == 6 && s.Slot0 == 1);
            mock.HotbarSlots.Add(new MockHotbarSlot(Bar0: 6, Slot0: 1, RefDid: 0u, ItemIid: freshWandIid, ShortcutType: 2));
            await mock.RaiseHotbarChangeAsync(bar0: 6, slot0: 1);

            // Immediately after OnHotbarChange (even BEFORE next tick!), stale 0 CHG on B7S2 must already be cleared!
            object postChangeSnap = getReadinessMethod.Invoke(engine, null)!;
            Array postChangeHr = (Array)postChangeSnap.GetType().GetProperty("HealReadiness")!.GetValue(postChangeSnap)!;
            string immediateSlot2Badge = (string)postChangeHr.GetValue(1)!.GetType().GetMethod("FormatBadge")!.Invoke(postChangeHr.GetValue(1), null)!;
            if (immediateSlot2Badge == "0 CHG")
                throw new Exception("Scenario N1c: OnHotbarChange did not immediately clear stale 0 CHG on swapped slot B7S2");

            mock.Self.DoubleProps[freshWandTimerProp] = 0.0;
            mock.SelfUpdatePropertiesCalls.Clear();
            await (Task)tickOnce.Invoke(engine, null)!;
            object swappedTickSnap = getReadinessMethod.Invoke(engine, null)!;
            Array swappedTickHr = (Array)swappedTickSnap.GetType().GetProperty("HealReadiness")!.GetValue(swappedTickSnap)!;
            string swappedSlot2Badge = (string)swappedTickHr.GetValue(1)!.GetType().GetMethod("FormatBadge")!.Invoke(swappedTickHr.GetValue(1), null)!;
            string swappedSlot2Name = (string)resolveDisplayNameMethod.Invoke(engine, [nSwapHealArr.GetValue(1)!])!;
            if (swappedSlot2Badge != "READY (9)"
                || swappedSlot2Name != "Wand of Heal (B7:S2)"
                || !mock.SelfUpdatePropertiesCalls[0].Contains(freshWandTimerProp))
            {
                throw new Exception($"Scenario N1c: Swapped item in same (Bar, Slot) stuck to old DID/charges (badge='{swappedSlot2Badge}', name='{swappedSlot2Name}')");
            }
            Console.WriteLine("PASS Scenario N1: Hotbar ItemIid>0&&RefDid==0 resolution, un-stacked clicky Ready (non-0 CHG), transient-null recovery, OnHotbarChange slot-swap, & Build Scanner search");

            // (N2) Multi-Selector Spells: 0x100011AD Spell_Array -> 0x10002CB2 Spell_Choice_Array -> 0x100011CB & 0x10002CB1 Spell_Selector -> 0x100011CB
            const uint multiResistDid = 0x76005E2Bu;
            const uint multiSubSpellDid = 0x76006518u;
            const uint multiChoiceDid = 0x76000300u;
            const uint multiChoiceMasterDid = 0x76000301u;
            const uint multiTimer1 = 0x1000AA01u;
            const uint multiTimer2 = 0x10001DCEu;
            const uint multiTimer3 = 0x10001DCFu;

            mock.RegisterWeenie(multiResistDid, "Resist Energy", new Dictionary<uint, object>
            {
                [0x10001AE6u] = true,
                [0x10001DCAu] = 0u,
                [0x10001DC6u] = 0u,
                [0x10001DC7u] = 0u,
                [0x100011ADu] = new uint[] { multiSubSpellDid }
            });
            mock.RegisterWeenie(multiSubSpellDid, "", new Dictionary<uint, object>
            {
                [0x100011CBu] = multiResistDid, // cycle back to master (matches real DDO .dat!)
                [0x10002CB2u] = new uint[] { multiChoiceDid }
            });
            mock.RegisterWeenie(multiChoiceDid, "", new Dictionary<uint, object>
            {
                [0x100011CBu] = multiChoiceMasterDid
            });
            mock.RegisterWeenie(multiChoiceMasterDid, "Resist Energy: Acid", new Dictionary<uint, object>
            {
                [0x10001DCAu] = multiTimer1,
                [0x10001DC6u] = multiTimer2,
                [0x10001DC7u] = multiTimer3,
                [0x10001DCBu] = 4.5
            });

            const uint selectorChildDid = 0x76007001u;
            const uint selectorParentDid = 0x76007002u;
            const uint selectorMasterDid = 0x76007003u;
            const uint selectorTimer1 = 0x1000BB01u;
            mock.RegisterWeenie(selectorChildDid, "Elemental Selector Choice", new Dictionary<uint, object>
            {
                [0x10001AE6u] = true,
                [0x10002CB1u] = selectorParentDid
            });
            mock.RegisterWeenie(selectorParentDid, "", new Dictionary<uint, object>
            {
                [0x100011CBu] = selectorMasterDid
            });
            mock.RegisterWeenie(selectorMasterDid, "Elemental Selector Master", new Dictionary<uint, object>
            {
                [0x10001DCAu] = selectorTimer1,
                [0x10001DCBu] = 8.0
            });

            object multiMeta = resolveMetaMethod.Invoke(engine, [multiResistDid])!;
            uint[] multiTimers = (uint[])multiMeta.GetType().GetProperty("CooldownTimerPropIds")!.GetValue(multiMeta)!;
            double multiBaseCd = (double)multiMeta.GetType().GetProperty("BaseCooldownSeconds")!.GetValue(multiMeta)!;
            uint multiResolvedDid = (uint)multiMeta.GetType().GetProperty("ResolvedActionDid")!.GetValue(multiMeta)!;
            if (multiTimers.Length != 3 || !multiTimers.Contains(multiTimer1) || Math.Abs(multiBaseCd - 4.5) > 0.01 || multiResolvedDid != multiResistDid)
                throw new Exception($"Scenario N2: Spell_Array -> Spell_Choice_Array -> Spell_Master resolution failed (timers={multiTimers.Length}, cd={multiBaseCd}, did=0x{multiResolvedDid:X})");

            object selMeta = resolveMetaMethod.Invoke(engine, [selectorChildDid])!;
            uint[] selTimers = (uint[])selMeta.GetType().GetProperty("CooldownTimerPropIds")!.GetValue(selMeta)!;
            double selBaseCd = (double)selMeta.GetType().GetProperty("BaseCooldownSeconds")!.GetValue(selMeta)!;
            if (selTimers.Length != 1 || selTimers[0] != selectorTimer1 || Math.Abs(selBaseCd - 8.0) > 0.01)
                throw new Exception($"Scenario N2: Spell_Selector -> Spell_Master resolution failed (timers={selTimers.Length}, cd={selBaseCd})");

            // Verify active SLA Feat's own Timer1 (e.g. Healing Pillar 0x70037367 -> 0x1000C7FF) is NEVER clobbered by Spell_Selector / Spell_Choice_Array!
            const uint healingPillarFeatDid = 0x70037367u;
            const uint healingPillarTimer1 = 0x1000C7FFu;
            mock.RegisterWeenie(healingPillarFeatDid, "Healing Pillar", new Dictionary<uint, object>
            {
                [0x10001AE6u] = true,
                [0x10001DCAu] = healingPillarTimer1,
                [0x10001DCBu] = 6.0,
                [0x10002CB1u] = selectorParentDid,
                [0x10002CB2u] = new uint[] { multiChoiceDid }
            });
            object pillarMeta = resolveMetaMethod.Invoke(engine, [healingPillarFeatDid])!;
            uint[] pillarTimers = (uint[])pillarMeta.GetType().GetProperty("CooldownTimerPropIds")!.GetValue(pillarMeta)!;
            uint pillarResolvedDid = (uint)pillarMeta.GetType().GetProperty("ResolvedActionDid")!.GetValue(pillarMeta)!;
            if (pillarResolvedDid != healingPillarFeatDid || pillarTimers.Length != 1 || pillarTimers[0] != healingPillarTimer1)
                throw new Exception($"Scenario N2: Active SLA Feat Timer1 was clobbered by Spell_Selector/Spell_Choice_Array (timers=[{string.Join(", ", pillarTimers.Select(t => $"0x{t:X}"))}])");
            Console.WriteLine("PASS Scenario N2: Multi-selector Spell_Choice_Array & Spell_Selector cooldown resolution + SLA Timer1 precedence");

            // (N3) Passive Self-Cast UpdateAsync Cooldown Timer Learning Fallback!
            const uint mysteryHealDid = 0x76009901u;
            const uint unrelatedTimerProp = 0x1000CC01u;
            const uint learnedTimerProp = 0x1000DD01u;
            mock.RegisterWeenie(mysteryHealDid, "Mystery SLA Heal", new Dictionary<uint, object>
            {
                [0x10001AE6u] = true // 0 static cooldown timers & 0 BaseCooldownSeconds!
            });

            engineType.GetProperty("PostCastProbeDelaysMs", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!
                .SetValue(engine, new int[] { 20, 80 });

            Array nLearnHealArr = Array.CreateInstance(scrollQcEntryType, 2);
            nLearnHealArr.SetValue(Activator.CreateInstance(scrollQcEntryType, 0, 0, mysteryHealDid, "Mystery SLA Heal", 0.0, true), 0);
            nLearnHealArr.SetValue(Activator.CreateInstance(scrollQcEntryType, 8, 2, 0u, "Backup Heal N3", 0.0, true), 1);
            object nLearnSettings = getSettingsMethod.Invoke(engine, null)!;
            nLearnSettings.GetType().GetProperty("QuickHealPriority")!.SetValue(nLearnSettings, nLearnHealArr);
            saveSettingsMethod.Invoke(engine, new[] { nLearnSettings });

            mock.SetPartyMembers([nInjured]);
            mock.ServerTimestamp = 3000.0;
            mock.Self.DoubleProps.Clear();
            mock.Self.DoublePropNames.Clear();
            // Pre-existing active cooldown BEFORE cast: must NOT be falsely learned!
            mock.Self.DoubleProps[unrelatedTimerProp] = 3060.0;
            mock.Self.DoublePropNames[unrelatedTimerProp] = "Unrelated_CooldownTimer";
            mock.SelfUpdateAsyncCount = 0;
            mock.OnSelfUpdateAsync = () =>
            {
                // Simulate server updating the newly triggered cooldown timer when UpdateAsync() runs!
                mock.Self.DoubleProps[learnedTimerProp] = 3012.0;
                mock.Self.DoublePropNames[learnedTimerProp] = "MysterySla_CooldownTimer";
                return Task.CompletedTask;
            };

            await (Task)tickOnce.Invoke(engine, null)!;

            mock.InvokeActionCalls.Clear();
            mock.InvokeHotbarCalls.Clear();
            await mock.InvokeChatCommandAsync("hh", "heal");
            if (mock.InvokeActionCalls.Count != 1 || mock.InvokeActionCalls[0] != (mysteryHealDid, nInjured.Id))
                throw new Exception("Scenario N3: Initial Quick-Cast did not dispatch Mystery SLA Heal");

            // Wait for coalesced post-cast UpdateAsync probe to discover learnedTimerProp!
            string learnedState0 = "";
            for (int w = 0; w < 40; w++)
            {
                await Task.Delay(15);
                object snap = getReadinessMethod.Invoke(engine, null)!;
                Array hr = (Array)snap.GetType().GetProperty("HealReadiness")!.GetValue(snap)!;
                learnedState0 = hr.GetValue(0)!.GetType().GetProperty("State")!.GetValue(hr.GetValue(0))!.ToString()!;
                if (mock.SelfUpdateAsyncCount >= 1 && learnedState0 == "OnCooldown")
                    break;
            }
            mock.OnSelfUpdateAsync = null;
            if (mock.SelfUpdateAsyncCount < 1 || learnedState0 != "OnCooldown")
                throw new Exception($"Scenario N3: Post-cast UpdateAsync probe did not learn cooldown timer (updateAsyncCalls={mock.SelfUpdateAsyncCount}, state={learnedState0})");

            // Next steady-state tick must hydrate learnedTimerProp (and NOT unrelatedTimerProp) via UpdateProperties!
            mock.SelfUpdatePropertiesCalls.Clear();
            await (Task)tickOnce.Invoke(engine, null)!;
            if (mock.SelfUpdatePropertiesCalls.Count != 1
                || !mock.SelfUpdatePropertiesCalls[0].Contains(learnedTimerProp)
                || mock.SelfUpdatePropertiesCalls[0].Contains(unrelatedTimerProp))
            {
                throw new Exception("Scenario N3: Learned cooldown timer was not selectively hydrated via UpdateProperties on subsequent tick");
            }

            // Next /hh heal must skip #1 Mystery SLA Heal (enforcing learned timer!) and cast #2 Backup Heal N3 (B8S2)!
            mock.InvokeActionCalls.Clear();
            mock.InvokeHotbarCalls.Clear();
            await mock.InvokeChatCommandAsync("hh", "heal");
            if (mock.InvokeActionCalls.Count != 0 || mock.InvokeHotbarCalls.Count != 1 || mock.InvokeHotbarCalls[0] != (7u, 1u, nInjured.Id))
                throw new Exception($"Scenario N3: Learned server cooldown did not skip #1 Mystery SLA Heal to #2 Backup Heal N3 (actions={mock.InvokeActionCalls.Count}, hotbars={mock.InvokeHotbarCalls.Count})");

            // Also verify post-cast learning on an ability that ALREADY has shared GlobalCooldown 0x10001DCF in .dat
            // while rejecting non-timer IDoubleProperty values (e.g. Stat_SpellPower / unnamed double props)!
            const uint learnedHotbarTimerProp = 0x1000EE01u;
            const uint bogusStatDoubleProp = 0x1000FF91u;
            const uint bogusUnnamedDoubleProp = 0x1000FF92u;
            const uint gcdOnlyClickyDid = 0x76009955u;
            mock.RegisterWeenie(gcdOnlyClickyDid, "GCD-Only Clicky Heal", new Dictionary<uint, object>
            {
                [0x10001AE6u] = true,
                [0x10001DC7u] = 0x10001DCFu // Only shared 1s GlobalCooldown in static .dat!
            });
            mock.HotbarSlots.RemoveAll(s => s.Bar0 == 7 && s.Slot0 == 0);
            mock.HotbarSlots.Add(new MockHotbarSlot(Bar0: 7, Slot0: 0, RefDid: gcdOnlyClickyDid, ItemIid: 0UL, ShortcutType: 1));
            await mock.RaiseHotbarChangeAsync(bar0: 7, slot0: 0);

            Array nManualLearnArr = Array.CreateInstance(scrollQcEntryType, 1);
            nManualLearnArr.SetValue(Activator.CreateInstance(scrollQcEntryType, 8, 1, 0u, "Manual Mystery Clicky", 0.0, true), 0);
            object nManualSettings = getSettingsMethod.Invoke(engine, null)!;
            nManualSettings.GetType().GetProperty("QuickHealPriority")!.SetValue(nManualSettings, nManualLearnArr);
            saveSettingsMethod.Invoke(engine, new[] { nManualSettings });
            mock.Self.DoubleProps[0x10001DCFu] = 0.0;
            mock.Self.DoublePropNames[0x10001DCFu] = "Global_CooldownTimer";
            await (Task)tickOnce.Invoke(engine, null)!;

            mock.SelfUpdateAsyncCount = 0;
            mock.OnSelfUpdateAsync = () =>
            {
                mock.Self.DoubleProps[0x10001DCFu] = 3001.0;
                mock.Self.DoubleProps[learnedHotbarTimerProp] = 3015.0;
                mock.Self.DoublePropNames[learnedHotbarTimerProp] = "ManualClicky_CooldownTimer";
                mock.Self.DoubleProps[bogusStatDoubleProp] = 3025.0;
                mock.Self.DoublePropNames[bogusStatDoubleProp] = "Stat_PositiveSpellPower";
                mock.Self.DoubleProps[bogusUnnamedDoubleProp] = 3030.0;
                return Task.CompletedTask;
            };
            await mock.RaiseHotbarUsageAsync(bar0: 7, slot0: 0, refDid: gcdOnlyClickyDid);
            string manualLearnedState = "";
            for (int w = 0; w < 40; w++)
            {
                await Task.Delay(15);
                object snap = getReadinessMethod.Invoke(engine, null)!;
                Array hr = (Array)snap.GetType().GetProperty("HealReadiness")!.GetValue(snap)!;
                double remCd = (double)hr.GetValue(0)!.GetType().GetProperty("CooldownRemainingSeconds")!.GetValue(hr.GetValue(0))!;
                manualLearnedState = hr.GetValue(0)!.GetType().GetProperty("State")!.GetValue(hr.GetValue(0))!.ToString()!;
                if (mock.SelfUpdateAsyncCount >= 1 && manualLearnedState == "OnCooldown" && remCd > 5.0)
                    break;
            }
            mock.OnSelfUpdateAsync = null;
            if (mock.SelfUpdateAsyncCount < 1 || manualLearnedState != "OnCooldown")
                throw new Exception($"Scenario N3: OnHotbarUsage post-cast probe did not learn personal timer alongside 0x10001DCF (calls={mock.SelfUpdateAsyncCount}, state={manualLearnedState})");

            mock.SelfUpdatePropertiesCalls.Clear();
            await (Task)tickOnce.Invoke(engine, null)!;
            if (!mock.SelfUpdatePropertiesCalls[0].Contains(learnedHotbarTimerProp)
                || !mock.SelfUpdatePropertiesCalls[0].Contains(0x10001DCFu)
                || mock.SelfUpdatePropertiesCalls[0].Contains(bogusStatDoubleProp)
                || mock.SelfUpdatePropertiesCalls[0].Contains(bogusUnnamedDoubleProp))
            {
                throw new Exception("Scenario N3: Post-cast probe failed to union personal timer with 0x10001DCF or leaked bogus non-timer IDoubleProperty");
            }
            Console.WriteLine("PASS Scenario N3: Passive post-cast UpdateAsync cooldown timer learning (Quick-Cast & OnHotbarUsage + 0x10001DCF union), non-timer double rejection, & UpdateProperties enforcement");

            // Scenario O: v1.8.0 Triage HUD Scale/Opacity chat commands + persistence & SelfOnly Quick-Heal routing!
            await mock.InvokeChatCommandAsync("hh", "raid on");
            await mock.InvokeChatCommandAsync("hh", "raidscale 1.35");
            await mock.InvokeChatCommandAsync("hh", "raidopacity 60");
            object oSet1 = getSettingsMethod.Invoke(engine, null)!;
            double oScale1 = (double)oSet1.GetType().GetProperty("RaidHudScale")!.GetValue(oSet1)!;
            int oOp1 = (int)oSet1.GetType().GetProperty("RaidHudOpacity")!.GetValue(oSet1)!;
            if (Math.Abs(oScale1 - 1.35) > 0.001 || oOp1 != 153)
                throw new Exception($"Scenario O: /hh raidscale 1.35 / raidopacity 60 failed (scale={oScale1}, opacity={oOp1})");

            await mock.InvokeChatCommandAsync("hh", "raid scale 0.80");
            await mock.InvokeChatCommandAsync("hh", "raid opacity 95");
            bool raidScaleOpacityPersisted = await WaitForJsonConditionAsync(
                charProfilePath,
                root => Math.Abs(root.GetProperty("RaidHudScale").GetDouble() - 0.80) <= 0.001
                    && root.GetProperty("RaidHudOpacity").GetInt32() == 242);
            if (!raidScaleOpacityPersisted)
            {
                throw new Exception("Scenario O: /hh raid scale/opacity did not persist RaidHudScale=0.80 & RaidHudOpacity=242");
            }

            // SelfOnly Quick-Heal routing: #1 Primal Scream (SelfOnly=true, B8S3) + #2 Ally Heal (SelfOnly=false, B8S4).
            PropertyInfo selfOnlyProp = scrollQcEntryType.GetProperty("SelfOnly")!;
            object primalEntry = Activator.CreateInstance(scrollQcEntryType, 8, 3, 0u, "Primal Scream", 0.0, true)!;
            selfOnlyProp.SetValue(primalEntry, true);
            object allyHealEntryO = Activator.CreateInstance(scrollQcEntryType, 8, 4, 0u, "Heal", 0.0, true)!;
            selfOnlyProp.SetValue(allyHealEntryO, false);

            Array oMixedArr = Array.CreateInstance(scrollQcEntryType, 2);
            oMixedArr.SetValue(primalEntry, 0);
            oMixedArr.SetValue(allyHealEntryO, 1);
            object oMixedSettings = getSettingsMethod.Invoke(engine, null)!;
            oMixedSettings.GetType().GetProperty("QuickHealPriority")!.SetValue(oMixedSettings, oMixedArr);
            saveSettingsMethod.Invoke(engine, new[] { oMixedSettings });

            mock.Self.HitPoints = 80;
            mock.Self.MaxHitPoints = 300;
            mock.Self.PositiveHealingMultiplier = 1f;
            nInjured.HitPoints = 60;
            nInjured.MaxHitPoints = 300;
            mock.SetPartyMembers([nInjured]);
            await (Task)tickOnce.Invoke(engine, null)!;

            Array oMembers = (Array)getMembersMethod.Invoke(engine, null)!;
            object oSelfSnap = oMembers.Cast<object>().First(m => (ulong)m.GetType().GetProperty("Id")!.GetValue(m)! == mock.Self.Id);
            object oAllySnap = oMembers.Cast<object>().First(m => (ulong)m.GetType().GetProperty("Id")!.GetValue(m)! == nInjured.Id);

            // Casting on ally skips #1 Primal Scream (SelfOnly) and casts #2 Heal (B8S4 -> Bar0=7, Slot0=3)!
            mock.InvokeHotbarCalls.Clear();
            object[] oAllyArgs = [oAllySnap, null!];
            bool oAllyOk = (bool)qcMemberM.Invoke(engine, oAllyArgs)!;
            if (!oAllyOk || mock.InvokeHotbarCalls.Count != 1 || mock.InvokeHotbarCalls[0] != (7u, 3u, nInjured.Id))
                throw new Exception($"Scenario O: Ally Quick-Cast should skip SelfOnly #1 and cast #2 Heal (B8S4), got ok={oAllyOk}, calls={mock.InvokeHotbarCalls.Count}, summary='{oAllyArgs[1]}'");

            // Casting on Self uses #1 Primal Scream (B8S3 -> Bar0=7, Slot0=2)!
            mock.InvokeHotbarCalls.Clear();
            object[] oSelfArgs = [oSelfSnap, null!];
            bool oSelfOk = (bool)qcMemberM.Invoke(engine, oSelfArgs)!;
            if (!oSelfOk || mock.InvokeHotbarCalls.Count != 1 || mock.InvokeHotbarCalls[0] != (7u, 2u, mock.Self.Id))
                throw new Exception($"Scenario O: Self Quick-Cast should cast SelfOnly #1 Primal Scream (B8S3), got ok={oSelfOk}, calls={mock.InvokeHotbarCalls.Count}, summary='{oSelfArgs[1]}'");

            // Chain with ONLY SelfOnly Primal Scream: CanHealMemberWithConfiguredChain(ally) == false, (self) == true!
            Array oSelfOnlyArr = Array.CreateInstance(scrollQcEntryType, 1);
            oSelfOnlyArr.SetValue(primalEntry, 0);
            object oSelfOnlySettings = getSettingsMethod.Invoke(engine, null)!;
            oSelfOnlySettings.GetType().GetProperty("QuickHealPriority")!.SetValue(oSelfOnlySettings, oSelfOnlyArr);
            saveSettingsMethod.Invoke(engine, new[] { oSelfOnlySettings });

            MethodInfo canHealMethod = engineType.GetMethod("CanHealMemberWithConfiguredChain", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
            bool canHealAlly = (bool)canHealMethod.Invoke(engine, [oAllySnap])!;
            bool canHealSelf = (bool)canHealMethod.Invoke(engine, [oSelfSnap])!;
            if (canHealAlly || !canHealSelf)
                throw new Exception($"Scenario O: SelfOnly-only chain must report CanHeal(ally)=false & CanHeal(self)=true (got ally={canHealAlly}, self={canHealSelf})");

            mock.InvokeHotbarCalls.Clear();
            object[] oAllyBlockedArgs = [oAllySnap, null!];
            bool oAllyBlockedOk = (bool)qcMemberM.Invoke(engine, oAllyBlockedArgs)!;
            if (oAllyBlockedOk || !((string)oAllyBlockedArgs[1]).Contains("self-only", StringComparison.OrdinalIgnoreCase))
                throw new Exception($"Scenario O: Ally Quick-Cast with only SelfOnly heals should skip with 'self-only' reason, got ok={oAllyBlockedOk}, summary='{oAllyBlockedArgs[1]}'");

            // With ONLY SelfOnly heals, hurt ally (20% HP) < hurt self (27% HP): QuickCastCriticalNow skips ally and heals Self!
            object oIncludeSelfSettings = getSettingsMethod.Invoke(engine, null)!;
            oIncludeSelfSettings.GetType().GetProperty("IncludeSelfInPartyMode")!.SetValue(oIncludeSelfSettings, true);
            oIncludeSelfSettings.GetType().GetProperty("HpThresholdPercent")!.SetValue(oIncludeSelfSettings, 50);
            saveSettingsMethod.Invoke(engine, new[] { oIncludeSelfSettings });
            await (Task)tickOnce.Invoke(engine, null)!;

            mock.InvokeHotbarCalls.Clear();
            object[] oCritArgs = [null!];
            bool oCritOk = (bool)engineType.GetMethod("QuickCastCriticalNow")!.Invoke(engine, oCritArgs)!;
            if (!oCritOk || mock.InvokeHotbarCalls.Count != 1 || mock.InvokeHotbarCalls[0] != (7u, 2u, mock.Self.Id))
                throw new Exception($"Scenario O: QuickCastCriticalNow with only SelfOnly heals should skip 20% ally and heal hurt Self (B8S3), got ok={oCritOk}, calls={mock.InvokeHotbarCalls.Count}, summary='{oCritArgs[0]}'");
            Console.WriteLine("PASS Scenario O: Triage HUD scale/opacity chat commands & persistence + SelfOnly Quick-Heal routing, critical-target skip, & triage isolation");

            // Scenario P: v1.8.0 Healing Amplification (0x10009A46/47/45), signed Negative_DamageVulnerability (0x10000B5C),
            //             Creature_Genus (0x10000ABC), Negative_NoReduction (0x1000BB5C), & 0x79000054 static-weenie trap defense!
            mock.Self.PositiveHealingMultiplier = 1.0f;
            mock.Self.NegativeHealingMultiplier = 1.0f; // Positive = Negative DAMAGE on living fleshy!
            mock.Self.RepairHealingMultiplier = 0.0f;
            mock.Self.PositiveHealingAmp = 155;
            mock.Self.NegativeHealingAmp = 15; // Epic Past Life non-enabling amp
            mock.Self.RepairHealingAmp = 15;   // Epic Past Life non-enabling amp
            mock.Self.CreatureGenus = 0x200000UL; // Humanoid
            mock.Self.NegativeNoReduction = 0;

            var pModernLich = new MockActor
            {
                Id = 0x0200000000000601UL,
                Name = "ModernPaleMaster",
                HitPoints = 100,
                MaxHitPoints = 300,
                LifeStateValue = mock.LifeStateAlive,
                PositiveHealingMultiplier = 0.5f,
                NegativeHealingMultiplier = -1.0f, // Negative = Negative HEALING!
                RepairHealingMultiplier = 0.0f,
                PositiveHealingAmp = 50,
                NegativeHealingAmp = 120,
                CreatureGenus = 0x400UL, // Undead
                Position = new Vector3(5f, 0f, 0f)
            };
            var pRemoteTrapAlly = new MockActor
            {
                Id = 0x0200000000000602UL,
                Name = "RemoteUnreplicated",
                HitPoints = 150,
                MaxHitPoints = 300,
                LifeStateValue = mock.LifeStateAlive,
                // All dynamic healing/amp/genus properties are NULL in InstanceProperties, while GetProperty leaks 0x79000054 RepairVuln=1.0!
                PositiveHealingMultiplier = null,
                NegativeHealingMultiplier = null,
                RepairHealingMultiplier = null,
                SimulateWeenieStaticRepairTrap = true,
                Position = new Vector3(8f, 0f, 0f)
            };
            var pZeroAmpFleshy = new MockActor
            {
                Id = 0x0200000000000603UL,
                Name = "ZeroAmpHumanoid",
                HitPoints = 180,
                MaxHitPoints = 300,
                LifeStateValue = mock.LifeStateAlive,
                // Unmodified PosVuln/NegVuln absent from InstanceProperties; only Humanoid Traits RepVuln=0 is dynamic!
                PositiveHealingMultiplier = null,
                NegativeHealingMultiplier = null,
                RepairHealingMultiplier = 0.0f,
                Position = new Vector3(9f, 0f, 0f)
            };

            mock.SetPartyMembers([pModernLich, pRemoteTrapAlly, pZeroAmpFleshy]);
            mock.SelfUpdatePropertiesCalls.Clear();
            await (Task)tickOnce.Invoke(engine, null)!;

            if (!mock.SelfUpdatePropertiesCalls.Any(arr =>
                    arr.Contains(HealingAmplificationPositivePropertyId)
                    && arr.Contains(HealingAmplificationNegativePropertyId)
                    && arr.Contains(HealingAmplificationRepairPropertyId)
                    && arr.Contains(CreatureGenusPropertyId)
                    && arr.Contains(NegativeNoReductionPropertyId)))
            {
                throw new Exception("Scenario P: Wave 2 UpdateProperties did not hydrate all 5 new Heal Amp / Genus / Negative_NoReduction properties");
            }

            Array pMembers = (Array)getMembersMethod.Invoke(engine, null)!;
            object pSelfSnap = pMembers.Cast<object>().First(m => (ulong)m.GetType().GetProperty("Id")!.GetValue(m)! == mock.Self.Id);
            object pLichSnap = pMembers.Cast<object>().First(m => (ulong)m.GetType().GetProperty("Id")!.GetValue(m)! == pModernLich.Id);
            object pRemoteSnap = pMembers.Cast<object>().First(m => (ulong)m.GetType().GetProperty("Id")!.GetValue(m)! == pRemoteTrapAlly.Id);

            float? pSelfPos = (float?)pSelfSnap.GetType().GetProperty("PositiveHealingMultiplier")!.GetValue(pSelfSnap);
            float? pSelfNeg = (float?)pSelfSnap.GetType().GetProperty("NegativeHealingMultiplier")!.GetValue(pSelfSnap);
            float? pSelfRep = (float?)pSelfSnap.GetType().GetProperty("RepairHealingMultiplier")!.GetValue(pSelfSnap);
            bool pSelfUndead = (bool)pSelfSnap.GetType().GetProperty("IsUndeadForm")!.GetValue(pSelfSnap)!;
            if (pSelfPos is null || MathF.Abs(pSelfPos.Value - 2.55f) > 0.001f
                || pSelfNeg is null || MathF.Abs(pSelfNeg.Value) > 0.001f
                || pSelfRep is null || MathF.Abs(pSelfRep.Value) > 0.001f
                || pSelfUndead)
            {
                throw new Exception($"Scenario P: Living fleshy Self expected Pos=2.55x, Neg=0x, Rep=0x, Undead=false; got Pos={pSelfPos}, Neg={pSelfNeg}, Rep={pSelfRep}, Undead={pSelfUndead}");
            }

            Type lifeEvalType = engineType.Assembly.GetType("VoK.HealersHelper.LifeStatusEvaluator")!;
            MethodInfo fmtTipMethod = lifeEvalType.GetMethod("FormatHealingProfileTooltipLines", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
            string pSelfTip = (string)fmtTipMethod.Invoke(null, [pSelfSnap, false])!;
            if (!pSelfTip.Contains("Healing: Pos 2.55x (+155 amp), Neg 0x, Repair 0x", StringComparison.Ordinal)
                || pSelfTip.Contains("(+15 amp)", StringComparison.Ordinal))
            {
                throw new Exception($"Scenario P: Unexpected fleshy Self tooltip: '{pSelfTip}'");
            }

            float? pLichPos = (float?)pLichSnap.GetType().GetProperty("PositiveHealingMultiplier")!.GetValue(pLichSnap);
            float? pLichNeg = (float?)pLichSnap.GetType().GetProperty("NegativeHealingMultiplier")!.GetValue(pLichSnap);
            bool pLichUndead = (bool)pLichSnap.GetType().GetProperty("IsUndeadForm")!.GetValue(pLichSnap)!;
            if (!pLichUndead || pLichPos is null || MathF.Abs(pLichPos.Value - 0.75f) > 0.001f
                || pLichNeg is null || MathF.Abs(pLichNeg.Value - 2.20f) > 0.001f)
            {
                throw new Exception($"Scenario P: Modern Pale Master expected Undead=true, Pos=0.75x, Neg=2.20x; got Undead={pLichUndead}, Pos={pLichPos}, Neg={pLichNeg}");
            }

            float? pRemoteRep = (float?)pRemoteSnap.GetType().GetProperty("RepairHealingMultiplier")!.GetValue(pRemoteSnap);
            bool pRemoteConstruct = (bool)pRemoteSnap.GetType().GetProperty("IsConstructRepairable")!.GetValue(pRemoteSnap)!;
            string pRemoteTip = (string)fmtTipMethod.Invoke(null, [pRemoteSnap, false])!;
            if (pRemoteRep.HasValue || pRemoteConstruct || pRemoteTip.Contains("Healing:", StringComparison.Ordinal))
            {
                throw new Exception($"Scenario P: Static-weenie 0x79000054 RepairVuln=1.0 leaked onto remote un-replicated ally (rep={pRemoteRep}, construct={pRemoteConstruct}, tip='{pRemoteTip}')");
            }

            object pZeroAmpSnap = pMembers.Cast<object>().First(m => (ulong)m.GetType().GetProperty("Id")!.GetValue(m)! == pZeroAmpFleshy.Id);
            string pZeroAmpTip = (string)fmtTipMethod.Invoke(null, [pZeroAmpSnap, false])!;
            if (!pZeroAmpTip.Contains("Healing: Pos 1x, Neg 0x, Repair 0x", StringComparison.Ordinal))
            {
                throw new Exception($"Scenario P: Unmodified-weenie 0-amp fleshy expected 'Healing: Pos 1x, Neg 0x, Repair 0x', got '{pZeroAmpTip}'");
            }
            Console.WriteLine("PASS Scenario P: 12-prop Wave 2 Heal Amp hydration, Pos 2.55x (+155 amp) / Neg 0x fleshy tooltip, Modern Undead 0.75x/2.2x, 0-amp Weenie default, & 0x79000054 trap defense");

            // Scenario J: Logout reloads shared healers-helper.json (preventing character-profile contamination),
            //             then re-login + immediate debounced save flush on Dispose()!
            await mock.InvokeChatCommandAsync("hh", "hp 73");
            mock.LoggedIn = false;
            await (Task)tickOnce.Invoke(engine, null)!;
            string? keyWhileLoggedOut = (string?)engineType.GetProperty("ActiveCharacterKey", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(engine);
            int hpWhileLoggedOut = (int)getSettingsMethod.Invoke(engine, null)!.GetType().GetProperty("HpThresholdPercent")!.GetValue(getSettingsMethod.Invoke(engine, null)!)!;
            if (keyWhileLoggedOut is not null || hpWhileLoggedOut == 73)
                throw new Exception($"Logout must clear ActiveCharacterKey and reload shared settings (key={keyWhileLoggedOut}, hp={hpWhileLoggedOut})");

            // Mutate shared settings while logged out (ResetUi) and verify HealerSelf's per-character file still has HpThresholdPercent=73!
            bool resetOk = (bool)pluginType.GetMethod("ResetUi")!.Invoke(plugin, null)!;
            if (!resetOk)
                throw new Exception("ResetUi() returned false");
            await Task.Delay(500);
            using (var sharedAfterLogout = JsonDocument.Parse(File.ReadAllText(Path.Combine(pluginFolder, "healers-helper.json"))))
            {
                if (sharedAfterLogout.RootElement.GetProperty("HpThresholdPercent").GetInt32() == 73)
                    throw new Exception("Character A's HpThresholdPercent=73 contaminated shared healers-helper.json after logout!");
            }
            using (var charAfterLogout = JsonDocument.Parse(File.ReadAllText(charProfilePath)))
            {
                if (charAfterLogout.RootElement.GetProperty("HpThresholdPercent").GetInt32() != 73)
                    throw new Exception("Logout did not flush HealerSelf's HpThresholdPercent=73 to per-character profile!");
            }
            Console.WriteLine("PASS Logout flushes character profile and reloads shared healers-helper.json without contamination");

            // Re-login as HealerSelf, mutate HpThresholdPercent=77, and immediately Dispose() BEFORE 250ms debounce fires!
            mock.LoggedIn = true;
            await (Task)tickOnce.Invoke(engine, null)!;
            await mock.InvokeChatCommandAsync("hh", "hp 77");
            pluginType.GetMethod("Dispose")!.Invoke(plugin, null);
            if (mock.ChatCommandHandlers.ContainsKey("hh"))
                throw new Exception("Dispose() did not remove 'hh' chat command handler");

            using (var disposedDoc = JsonDocument.Parse(File.ReadAllText(charProfilePath)))
            {
                if (disposedDoc.RootElement.GetProperty("HpThresholdPercent").GetInt32() != 77)
                    throw new Exception("Dispose() did not synchronously flush pending debounced settings to per-character profile");
            }
            Console.WriteLine("PASS ResetUi(), Dispose() cleanup, and synchronous debounced-save flush on Dispose()");
    }

    private static async Task<bool> WaitForJsonConditionAsync(string path, Func<JsonElement, bool> predicate, int timeoutMs = 2500)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            if (File.Exists(path))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(path));
                    if (predicate(doc.RootElement))
                        return true;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (JsonException) { }
                catch (KeyNotFoundException) { }
            }

            if (sw.ElapsedMilliseconds >= timeoutMs)
                return false;

            await Task.Delay(25).ConfigureAwait(false);
        }
    }

    private static async Task<object?> InvokeGenericTaskAsObjectAsync(MethodInfo method, object target)
    {
        Task task = (Task)method.Invoke(target, null)!;
        await task.ConfigureAwait(false);
        return task.GetType().GetProperty("Result")!.GetValue(task);
    }

    private sealed record MockHotbarSlot(uint Bar0, uint Slot0, uint RefDid, ulong ItemIid, uint ShortcutType, ushort MetamagicsOn = 0, ushort MetamagicsOff = 0);

    private sealed class IsolatedPluginAlc : AssemblyLoadContext
    {
        private readonly string _sdkPath;

        public IsolatedPluginAlc(string sdkPath, bool isCollectible = true) : base(isCollectible: isCollectible)
        {
            _sdkPath = sdkPath;
        }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (string.Equals(assemblyName.Name, "VoK.Sdk", StringComparison.OrdinalIgnoreCase))
                return LoadFromAssemblyPath(_sdkPath);
            return null;
        }
    }

    private sealed class MockActor
    {
        public ulong Id { get; init; }
        public string Name { get; init; } = "";
        public int HitPoints { get; set; }
        public int MaxHitPoints { get; set; }
        public int TempHitPoints { get; set; }
        public int SpellPoints { get; set; }
        public int MaxSpellPoints { get; set; }
        public bool IsDeleted { get; set; }
        public bool InEntityBubble { get; set; } = true;
        public object? LifeStateValue { get; set; }
        public long? SoulStoneId { get; set; }
        public int? IncapacitatedBonus { get; set; }
        public float? PositiveHealingMultiplier { get; set; }
        public float? NegativeHealingMultiplier { get; set; }
        public float? RepairHealingMultiplier { get; set; }
        public int? PositiveHealingAmp { get; set; }
        public int? NegativeHealingAmp { get; set; }
        public int? RepairHealingAmp { get; set; }
        public ulong? CreatureGenus { get; set; }
        public int? NegativeNoReduction { get; set; }
        public bool SimulateWeenieStaticRepairTrap { get; set; }
        public int? ResurrectWarded { get; set; }
        public byte Region { get; set; } = 1;
        public uint InstanceId { get; set; } = 1;
        public byte LandblockX { get; set; } = 10;
        public byte LandblockY { get; set; } = 10;
        public Vector3? Position { get; set; }
        public Dictionary<uint, double> DoubleProps { get; } = new();
        public Dictionary<uint, string> DoublePropNames { get; } = new();
        public Dictionary<uint, float> FloatProps { get; } = new();
        public Dictionary<uint, int> IntProps { get; } = new();
        public List<uint> InstanceGrantedFeatDids { get; } = new();
    }

    private sealed class MockItemEntity
    {
        public ulong Id { get; init; }
        public uint? WeenieId { get; init; }
        public string WeenieName { get; init; } = "";
        public string Name { get; init; } = "";
        public bool IsDeleted { get; set; }
        public Dictionary<uint, object> WeenieProps { get; init; } = new();
        public Dictionary<uint, int> InstanceIntProps { get; init; } = new();
        public List<uint[]> UpdatePropertiesCalls { get; } = new();
    }

    private sealed class Dh5MockHarness
    {
        public Assembly Sdk { get; }
        public object LifeStateAlive { get; }
        public object LifeStateIncap { get; }
        public object LifeStateDead { get; }
        public string ServerName { get; set; } = "Argonnessen";
        public int WaveDelayMs { get; set; }
        public bool LoggedIn { get; set; } = true;

        public MockActor Self { get; }
        public MockActor ActiveSelf { get; private set; }
        public MockActor Tank { get; }
        public MockActor Wizard { get; }

        public int LifeStateHydrationCount;
        public int SoulStoneHydrationCount;
        public int IncapBonusHydrationCount;
        public int PositiveMultHydrationCount;
        public int NegativeMultHydrationCount;
        public int RepairMultHydrationCount;
        public int ResurrectWardedHydrationCount;
        public int MaxConcurrentGetEntity;
        public int MaxConcurrentUpdateProperties;
        private int _inFlightGetEntity;
        private int _inFlightUpdateProperties;

        public int SelectObjectCalls;
        public double ServerTimestamp;
        public Func<uint, uint, ulong?, bool>? InvokeHotbarReturnOverride;
        public List<(uint Bar, uint Slot, ulong? TargetId)> InvokeHotbarCalls { get; } = new();
        public List<(uint Bar0, uint Slot0, uint ShortcutType, uint RefDid, ushort MmOn, ushort MmOff)> SetHotbarShortcutCalls { get; } = new();
        public List<(uint Did, ulong TargetId)> InvokeActionCalls { get; } = new();
        public List<uint[]> SelfUpdatePropertiesCalls { get; } = new();
        public int SelfUpdateAsyncCount;
        public Func<Task>? OnSelfUpdateAsync;
        public List<string> PrintedChatLines { get; } = new();
        public Dictionary<string, Delegate> ChatCommandHandlers { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<Func<ulong, bool, Task>> PartyConnectionHandlers { get; } = new();
        public List<Delegate> KeyDownHandlers { get; } = new();
        public List<Delegate> HotbarUsageHandlers { get; } = new();
        public List<Delegate> HotbarChangeHandlers { get; } = new();
        public List<MockHotbarSlot> HotbarSlots { get; } = new();
        public List<uint> PreparedSpellDids { get; } = new();
        public List<uint> KnownSpellDids { get; } = new();
        public List<(string Name, uint[] Selected)> DestinyTrees { get; } = new();
        public List<uint> CharacterBuildFeatDids { get; } = new();
        public List<uint> CharacterTrainedSpellDids { get; } = new();
        public List<uint> GrsTrainedFeatDids { get; } = new();

        private readonly Dictionary<uint, (string Name, Dictionary<uint, object> Props, bool RawUInt32Only)> _weenies = new();

        public object GameDataProxy { get; }
        public object EventProviderProxy { get; }

        private readonly object _partyProxy;
        private readonly Dictionary<ulong, MockActor> _actorsById = new();
        private readonly Dictionary<ulong, MockItemEntity> _itemsById = new();
        private readonly Dictionary<ulong, object> _entityProxies = new();
        private readonly MethodInfo _delayedEntityFetchMethod;
        private object _partyMembersList;

        public Dh5MockHarness(Assembly sdk)
        {
            Sdk = sdk;
            Type lifeEnum = sdk.GetType("VoK.Sdk.Ddo.Enums.LifeState")!;
            LifeStateAlive = Enum.Parse(lifeEnum, "Alive");
            LifeStateIncap = Enum.Parse(lifeEnum, "Incapacitated");
            LifeStateDead = Enum.Parse(lifeEnum, "Dead");
            _delayedEntityFetchMethod = typeof(Dh5MockHarness)
                .GetMethod(nameof(RunDelayedEntityFetchAsync), BindingFlags.Instance | BindingFlags.NonPublic)!
                .MakeGenericMethod(sdk.GetType("VoK.Sdk.IEntity")!);

            // Use valid player IIDs (MSB 0x02 for DDO players so EntityExtensions.IsPlayer is true)
            Self = new MockActor { Id = 0x0200000000000001UL, Name = "HealerSelf", HitPoints = 400, MaxHitPoints = 400, SpellPoints = 1800, MaxSpellPoints = 2000, LifeStateValue = LifeStateAlive };
            ActiveSelf = Self;
            Tank = new MockActor { Id = 0x0200000000000002UL, Name = "Tank", HitPoints = -4, MaxHitPoints = 200, TempHitPoints = 150, SpellPoints = 0, MaxSpellPoints = 0, LifeStateValue = LifeStateIncap };
            Wizard = new MockActor { Id = 0x0200000000000003UL, Name = "Wizard", HitPoints = -15, MaxHitPoints = 200, SpellPoints = 400, MaxSpellPoints = 1500, LifeStateValue = LifeStateDead };

            RegisterActor(Self);
            _partyMembersList = BuildPartyMembersList([Tank, Wizard]);

            _partyProxy = CreateProxy(sdk.GetType("VoK.Sdk.Ddo.IPartyEventProvider")!, (m, _) =>
            {
                if (m.Name == "get_OnMemberConnectionChanged")
                    return CreateProxy(m.ReturnType, (rm, rargs) =>
                    {
                        if (rm.Name == "AddHandler" && rargs?[0] is Func<ulong, bool, Task> fn)
                            PartyConnectionHandlers.Add(fn);
                        return null;
                    });
                return CreateNoOpRegistrar(m.ReturnType);
            });

            EventProviderProxy = CreateProxy(sdk.GetType("VoK.Sdk.Ddo.IDdoEventProvider")!, (m, _) =>
            {
                if (m.Name == "get_Party")
                    return _partyProxy;
                if (m.Name == "get_KeyDown")
                    return CreateProxy(m.ReturnType, (rm, rargs) =>
                    {
                        if (rm.Name == "AddHandler" && rargs is { Length: 1 } && rargs[0] is Delegate del)
                            KeyDownHandlers.Add(del);
                        return null;
                    });
                if (m.Name == "get_OnHotbarUsage")
                    return CreateProxy(m.ReturnType, (rm, rargs) =>
                    {
                        if (rm.Name == "AddHandler" && rargs is { Length: 1 } && rargs[0] is Delegate del)
                            HotbarUsageHandlers.Add(del);
                        return null;
                    });
                if (m.Name == "get_OnHotbarChange")
                    return CreateProxy(m.ReturnType, (rm, rargs) =>
                    {
                        if (rm.Name == "AddHandler" && rargs is { Length: 1 } && rargs[0] is Delegate del)
                            HotbarChangeHandlers.Add(del);
                        return null;
                    });
                if (m.Name == "get_OnChatCommand")
                    return CreateProxy(m.ReturnType, (rm, rargs) =>
                    {
                        if (rm.Name == "AddHandler" && rargs is { Length: 2 } && rargs[0] is string tok && rargs[1] is Delegate del)
                        {
                            ChatCommandHandlers[tok] = del;
                            return true;
                        }
                        if (rm.Name == "RemoveHandler" && rargs is { Length: 1 } && rargs[0] is string remTok)
                        {
                            ChatCommandHandlers.Remove(remTok);
                        }
                        return null;
                    });
                return CreateNoOpRegistrar(m.ReturnType);
            });

            GameDataProxy = CreateProxy(sdk.GetType("VoK.Sdk.Ddo.IDdoGameDataProvider")!, (m, args) =>
            {
                switch (m.Name)
                {
                    case "GetCurrentCharacterId":
                        return LoggedIn ? (ulong?)ActiveSelf.Id : null;
                    case "GetServerName":
                        return ServerName;
                    case "GetCurrentCharacterAsync":
                        return FromResultTyped(sdk.GetType("VoK.Sdk.IEntity")!, _entityProxies[ActiveSelf.Id]);
                    case "GetCurrentCharacterNameAsync":
                        return Task.FromResult(ActiveSelf.Name);
                    case "InTownAsync":
                        return Task.FromResult<bool?>(false);
                    case "get_Party":
                        return CreateProxy(sdk.GetType("VoK.Sdk.Ddo.IPartyProvider")!, (pm, _) => pm.Name switch
                        {
                            "GetMembers" => _partyMembersList,
                            _ => DefaultFor(pm.ReturnType)
                        });
                    case "GetPartyMembers":
                        return _partyMembersList;
                    case "GetEntityAsync":
                        ulong eid = (ulong)args![0]!;
                        object? found = null;
                        if (_actorsById.TryGetValue(eid, out MockActor? actor))
                        {
                            found = actor.InEntityBubble && _entityProxies.TryGetValue(eid, out object? proxy)
                                ? proxy
                                : null;
                        }
                        else if (_itemsById.ContainsKey(eid) && _entityProxies.TryGetValue(eid, out object? itemProxy))
                        {
                            found = itemProxy;
                        }
                        return WaveDelayMs > 0
                            ? _delayedEntityFetchMethod.Invoke(this, new[] { (object)WaveDelayMs, found })!
                            : FromResultTyped(sdk.GetType("VoK.Sdk.IEntity")!, found);
                    case "GetEntityLocation":
                        ulong lid = (ulong)args![0]!;
                        return _actorsById.TryGetValue(lid, out MockActor? locActor) && locActor.Position.HasValue
                            ? CreateLocationProxy(locActor)
                            : null;
                    case "GetSelectedObjectId":
                        return (ulong?)0x0300000000000999UL; // Hard-targeted raid boss
                    case "SelectObject":
                        SelectObjectCalls++;
                        return null;
                    case "InvokeHotbar":
                        uint hbBar = (uint)args![0]!;
                        uint hbSlot = (uint)args[1]!;
                        ulong? hbTarget = (ulong?)args[2];
                        InvokeHotbarCalls.Add((hbBar, hbSlot, hbTarget));
                        return InvokeHotbarReturnOverride is not null
                            ? InvokeHotbarReturnOverride(hbBar, hbSlot, hbTarget)
                            : true;
                    case "SetHotbarShortcut":
                        uint sbBar = (uint)args![0]!;
                        uint sbSlot = (uint)args[1]!;
                        uint sbType = (uint)args[2]!;
                        uint sbRef = (uint)args[3]!;
                        ushort sbOn = (ushort)args[4]!;
                        ushort sbOff = (ushort)args[5]!;
                        SetHotbarShortcutCalls.Add((sbBar, sbSlot, sbType, sbRef, sbOn, sbOff));
                        HotbarSlots.RemoveAll(s => s.Bar0 == sbBar && s.Slot0 == sbSlot);
                        HotbarSlots.Add(new MockHotbarSlot(sbBar, sbSlot, sbRef, 0UL, sbType, sbOn, sbOff));
                        return true;
                    case "InvokeAction":
                        InvokeActionCalls.Add(((uint)args![0]!, (ulong)args[1]!));
                        return null;
                    case "GetServerTimestamp":
                        return ServerTimestamp;
                    case "GetHotbarMap":
                        return BuildHotbarMapList();
                    case "GetSpellbooks":
                        return BuildSpellbooksList();
                    case "get_DestinyTrees":
                        return BuildEnhancementTreesList(DestinyTrees);
                    case "GetWeenieProperties":
                        return BuildWeeniePropsProxy((uint)args![0]!);
                    case "GetCharacterBuildDataAsync":
                        return FromResultTyped(sdk.GetType("VoK.Sdk.Ddo.ICharacter")!, BuildCharacterBuildProxy());
                    case "Print":
                        PrintedChatLines.Add((string)(args![0] ?? ""));
                        return true;
                    case "GetGameWindowHandle":
                        return IntPtr.Zero;
                    case "get_GameProcess":
                    case "get_Keymap":
                        return null;
                    case "GetCharacterNameFromId":
                        ulong cid = (ulong)args![0]!;
                        return _actorsById.TryGetValue(cid, out MockActor? named) ? named.Name : Self.Name;
                    default:
                        return DefaultFor(m.ReturnType);
                }
            });
        }

        public void SetActiveSelf(MockActor actor)
        {
            RegisterActor(actor);
            ActiveSelf = actor;
        }

        public void RegisterWeenie(uint did, string name, Dictionary<uint, object> props, bool rawUInt32Only = false)
        {
            _weenies[did] = (name, props, rawUInt32Only);
        }

        public void RegisterItemEntity(MockItemEntity item)
        {
            _itemsById[item.Id] = item;
            _entityProxies[item.Id] = CreateItemEntityProxy(item);
        }

        public async Task RaiseHotbarUsageAsync(uint bar0, uint slot0, uint refDid, ulong itemIid = 0, uint shortcutType = 1)
        {
            object slotProxy = CreateHotbarSlotProxy(new MockHotbarSlot(bar0, slot0, refDid, itemIid, shortcutType));
            foreach (var h in HotbarUsageHandlers)
                await (Task)h.DynamicInvoke(slotProxy)!;
        }

        public async Task RaiseHotbarChangeAsync(uint bar0, uint slot0)
        {
            Type hcType = Sdk.GetType("VoK.Sdk.Ddo.HotbarChangeArgs")!;
            object args = Activator.CreateInstance(hcType, new object[] { bar0, slot0 })!;
            foreach (var h in HotbarChangeHandlers)
                await (Task)h.DynamicInvoke(args)!;
        }

        private object CreateHotbarSlotProxy(MockHotbarSlot slot) =>
            CreateProxy(Sdk.GetType("VoK.Sdk.Ddo.IHotbarSlot")!, (m, _) => m.Name switch
            {
                "get_Bar" => slot.Bar0,
                "get_Slot" => slot.Slot0,
                "get_ReferenceDid" => slot.RefDid,
                "get_ItemIid" => slot.ItemIid,
                "get_ShortcutType" => slot.ShortcutType,
                "get_MetamagicsOn" => slot.MetamagicsOn,
                "get_MetamagicsOff" => slot.MetamagicsOff,
                _ => DefaultFor(m.ReturnType)
            });

        private object BuildHotbarMapList()
        {
            Type slotType = Sdk.GetType("VoK.Sdk.Ddo.IHotbarSlot")!;
            Array arr = Array.CreateInstance(slotType, HotbarSlots.Count);
            for (int i = 0; i < HotbarSlots.Count; i++)
                arr.SetValue(CreateHotbarSlotProxy(HotbarSlots[i]), i);
            return arr;
        }

        private object BuildSpellbooksList()
        {
            Type bookType = Sdk.GetType("VoK.Sdk.Ddo.ISpellbook")!;
            var listType = typeof(List<>).MakeGenericType(bookType);
            var list = Activator.CreateInstance(listType)!;
            if (PreparedSpellDids.Count == 0 && KnownSpellDids.Count == 0)
                return list;
            object book = CreateProxy(bookType, (m, _) => m.Name switch
            {
                "get_PreparedSpells" => PreparedSpellDids.ToList(),
                "get_KnownSpells" => KnownSpellDids.ToList(),
                _ => DefaultFor(m.ReturnType)
            });
            listType.GetMethod("Add")!.Invoke(list, new[] { book });
            return list;
        }

        private object BuildEnhancementTreesList(List<(string Name, uint[] Selected)> trees)
        {
            Type treeType = Sdk.GetType("VoK.Sdk.Ddo.IEnhancementTree")!;
            var listType = typeof(List<>).MakeGenericType(treeType);
            var list = Activator.CreateInstance(listType)!;
            var add = listType.GetMethod("Add")!;
            foreach (var (name, selected) in trees)
            {
                object proxy = CreateProxy(treeType, (m, _) => m.Name switch
                {
                    "get_Name" => name,
                    "get_SelectedEnhancements" => selected,
                    _ => DefaultFor(m.ReturnType)
                });
                add.Invoke(list, new[] { proxy });
            }
            return list;
        }

        private object? BuildWeeniePropsProxy(uint did)
        {
            if (!_weenies.TryGetValue(did, out var entry))
                return null;
            return BuildPropertyCollectionProxy(entry.Name, entry.Props, entry.RawUInt32Only);
        }

        private object BuildPropertyCollectionProxy(string name, Dictionary<uint, object> props, bool rawUInt32Only = false)
        {
            Type propCollType = Sdk.GetType("VoK.Sdk.Properties.IPropertyCollection")!;
            Type u32PropType = Sdk.GetType("VoK.Sdk.Properties.IUInt32Property")!;
            Type i32PropType = Sdk.GetType("VoK.Sdk.Properties.IInt32Property")!;
            Type dblPropType = Sdk.GetType("VoK.Sdk.Properties.IDoubleProperty")!;
            Type sipPropType = Sdk.GetType("VoK.Sdk.Properties.IStringInfoProperty")!;
            Type arrPropType = Sdk.GetType("VoK.Sdk.Properties.IArrayProperty")!;
            Type iPropType = Sdk.GetType("VoK.Sdk.Properties.IProperty")!;

            object MakeArrayProp(uint pid, uint[] dids)
            {
                var listType = typeof(List<>).MakeGenericType(iPropType);
                var list = Activator.CreateInstance(listType)!;
                var add = listType.GetMethod("Add")!;
                foreach (uint itemDid in dids)
                {
                    uint captured = itemDid;
                    object elem = CreateProxy(i32PropType, (pm, _) => pm.Name switch
                    {
                        "get_PropertyId" => 0x10002CB0u,
                        "get_Int32Value" => (int?)unchecked((int)captured),
                        "get_Value" => unchecked((int)captured),
                        _ => DefaultFor(pm.ReturnType)
                    });
                    add.Invoke(list, new[] { elem });
                }
                return CreateProxy(arrPropType, (am, _) => am.Name switch
                {
                    "get_PropertyId" => pid,
                    "get_Properties" => list,
                    _ => DefaultFor(am.ReturnType)
                });
            }

            object? MakeProp(uint pid, object val) => val switch
            {
                uint[] arr => MakeArrayProp(pid, arr),
                uint uv => CreateProxy(u32PropType, (pm, _) => pm.Name switch
                {
                    "get_PropertyId" => pid,
                    "get_UInt32Value" => (uint?)uv,
                    "get_Value" => uv,
                    _ => DefaultFor(pm.ReturnType)
                }),
                int iv => CreateProxy(i32PropType, (pm, _) => pm.Name switch
                {
                    "get_PropertyId" => pid,
                    "get_Int32Value" => (int?)iv,
                    "get_Value" => iv,
                    _ => DefaultFor(pm.ReturnType)
                }),
                double dv => CreateProxy(dblPropType, (pm, _) => pm.Name switch
                {
                    "get_PropertyId" => pid,
                    "get_DoubleValue" => (double?)dv,
                    "get_Value" => dv,
                    _ => DefaultFor(pm.ReturnType)
                }),
                string sv => CreateProxy(sipPropType, (pm, _) => pm.Name switch
                {
                    "get_PropertyId" => pid,
                    "get_Text" => sv,
                    "get_Value" => sv,
                    _ => DefaultFor(pm.ReturnType)
                }),
                bool bv => CreateProxy(iPropType, (pm, _) => pm.Name switch
                {
                    "get_PropertyId" => pid,
                    "get_Value" => bv,
                    _ => DefaultFor(pm.ReturnType)
                }),
                _ => CreateProxy(u32PropType, (pm, _) => pm.Name switch
                {
                    "get_PropertyId" => pid,
                    "get_Value" => val,
                    _ => DefaultFor(pm.ReturnType)
                })
            };

            return CreateProxy(propCollType, (cm, cargs) =>
            {
                if (cm.Name == "get_Name") return name;
                if (cargs is { Length: 1 } && cargs[0] is uint pid)
                {
                    bool found = props.TryGetValue(pid, out object? val);
                    return cm.Name switch
                    {
                        "GetPropertyIdProperty" => !rawUInt32Only && found && val is uint uv ? MakeProp(pid, uv) : null,
                        "GetUInt32PropertyValue" => !rawUInt32Only && found && val is uint uv ? (uint?)uv : null,
                        "GetInt32PropertyValue" => found && val is int iv ? (int?)iv : null,
                        "GetDoublePropertyValue" => found && val is double dv ? (double?)dv : null,
                        "GetStringInfoProperty" => found && val is string sv ? MakeProp(pid, sv) : null,
                        "GetArrayProperty" => found && val is uint[] arr ? MakeArrayProp(pid, arr) : null,
                        "GetProperty" => found && val is not null ? MakeProp(pid, val) : null,
                        _ => DefaultFor(cm.ReturnType)
                    };
                }
                return DefaultFor(cm.ReturnType);
            });
        }

        private object CreateItemEntityProxy(MockItemEntity item)
        {
            Type propCollType = Sdk.GetType("VoK.Sdk.Properties.IPropertyCollection")!;
            Type i32PropType = Sdk.GetType("VoK.Sdk.Properties.IInt32Property")!;
            object weeniePropsProxy = BuildPropertyCollectionProxy("", item.WeenieProps);

            object? LookupInstProp(uint pid)
            {
                if (item.InstanceIntProps.TryGetValue(pid, out int iv))
                {
                    return CreateProxy(i32PropType, (pm, _) => pm.Name switch
                    {
                        "get_PropertyId" => pid,
                        "get_Int32Value" => (int?)iv,
                        "get_Value" => iv,
                        _ => DefaultFor(pm.ReturnType)
                    });
                }
                return null;
            }

            object instPropsProxy = CreateProxy(propCollType, (cm, cargs) =>
            {
                if (cargs is { Length: 1 } && cargs[0] is uint pid)
                {
                    return cm.Name switch
                    {
                        "GetProperty" => LookupInstProp(pid),
                        "GetInt32PropertyValue" => item.InstanceIntProps.TryGetValue(pid, out int iv) ? (int?)iv : null,
                        _ => DefaultFor(cm.ReturnType)
                    };
                }
                return DefaultFor(cm.ReturnType);
            });

            MethodInfo weenieGetProp = propCollType.GetMethods()
                .First(mi => mi.Name == "GetProperty" && !mi.IsGenericMethod && mi.GetParameters().Length == 1);
            return CreateProxy(Sdk.GetType("VoK.Sdk.IEntity")!, (m, args) => m.Name switch
            {
                "get_InstanceId" => item.Id,
                "get_WeenieId" => item.WeenieId,
                "get_WeenieName" => item.WeenieName,
                "get_Name" => item.Name,
                "get_IsDeleted" => item.IsDeleted,
                "get_WeeniePropertyCollection" => weeniePropsProxy,
                "get_InstanceProperties" => instPropsProxy,
                "GetProperty" when args is { Length: 1 } => LookupInstProp((uint)args[0]!) ?? weenieGetProp.Invoke(weeniePropsProxy, args),
                "UpdateProperties" => HandleItemUpdateProperties(item, args),
                _ => DefaultFor(m.ReturnType)
            });
        }

        private static Task HandleItemUpdateProperties(MockItemEntity item, object?[]? args)
        {
            if (args is { Length: 1 } && args[0] is IEnumerable<uint> ids)
                item.UpdatePropertiesCalls.Add(ids.ToArray());
            return Task.CompletedTask;
        }

        private object BuildCharacterBuildProxy()
        {
            Type charType = Sdk.GetType("VoK.Sdk.Ddo.ICharacter")!;
            Type propCollType = Sdk.GetType("VoK.Sdk.Properties.IPropertyCollection")!;
            Type arrPropType = Sdk.GetType("VoK.Sdk.Properties.IArrayProperty")!;
            Type u32PropType = Sdk.GetType("VoK.Sdk.Properties.IUInt32Property")!;
            Type iPropType = Sdk.GetType("VoK.Sdk.Properties.IProperty")!;

            var featItemListType = typeof(List<>).MakeGenericType(iPropType);
            var featItemList = Activator.CreateInstance(featItemListType)!;
            var addItem = featItemListType.GetMethod("Add")!;
            foreach (uint featDid in CharacterBuildFeatDids)
            {
                uint captured = featDid;
                object item = CreateProxy(u32PropType, (pm, _) => pm.Name switch
                {
                    "get_PropertyId" => 0x10001516u,
                    "get_UInt32Value" => (uint?)captured,
                    "get_Value" => captured,
                    _ => DefaultFor(pm.ReturnType)
                });
                addItem.Invoke(featItemList, new[] { item });
            }

            object featArrayProp = CreateProxy(arrPropType, (am, _) => am.Name switch
            {
                "get_PropertyId" => 0x10001510u,
                "get_Properties" => featItemList,
                _ => DefaultFor(am.ReturnType)
            });

            var rootList = Activator.CreateInstance(featItemListType)!;
            addItem.Invoke(rootList, new[] { featArrayProp });

            if (GrsTrainedFeatDids.Count > 0)
            {
                var grsList = Activator.CreateInstance(featItemListType)!;
                foreach (uint grsDid in GrsTrainedFeatDids)
                {
                    uint captured = grsDid;
                    object grsItem = CreateProxy(u32PropType, (pm, _) => pm.Name switch
                    {
                        "get_PropertyId" => 0x100025BEu,
                        "get_UInt32Value" => (uint?)captured,
                        "get_Value" => captured,
                        _ => DefaultFor(pm.ReturnType)
                    });
                    addItem.Invoke(grsList, new[] { grsItem });
                }
                object advFeatArrProp = CreateProxy(arrPropType, (am, _) => am.Name switch
                {
                    "get_PropertyId" => 0x10002125u,
                    "get_Properties" => grsList,
                    _ => DefaultFor(am.ReturnType)
                });
                addItem.Invoke(rootList, new[] { advFeatArrProp });
            }

            if (CharacterTrainedSpellDids.Count > 0)
            {
                var spellArrList = Activator.CreateInstance(featItemListType)!;
                foreach (uint spDid in CharacterTrainedSpellDids)
                {
                    uint captured = spDid;
                    object spItem = CreateProxy(u32PropType, (pm, _) => pm.Name switch
                    {
                        "get_PropertyId" => 0x100012E8u,
                        "get_UInt32Value" => (uint?)captured,
                        "get_Value" => captured,
                        _ => DefaultFor(pm.ReturnType)
                    });
                    addItem.Invoke(spellArrList, new[] { spItem });
                }
                object advSpellArrProp = CreateProxy(arrPropType, (am, _) => am.Name switch
                {
                    "get_PropertyId" => 0x10001529u,
                    "get_Properties" => spellArrList,
                    _ => DefaultFor(am.ReturnType)
                });
                addItem.Invoke(rootList, new[] { advSpellArrProp });
            }

            object charProps = CreateProxy(propCollType, (cm, _) => cm.Name switch
            {
                "get_Properties" => rootList,
                _ => DefaultFor(cm.ReturnType)
            });

            return CreateProxy(charType, (m, _) => m.Name switch
            {
                "get_Id" => ActiveSelf.Id,
                "get_Name" => ActiveSelf.Name,
                "get_Properties" => charProps,
                _ => DefaultFor(m.ReturnType)
            });
        }

        public void ResetHydrationCounters()
        {
            LifeStateHydrationCount = 0;
            SoulStoneHydrationCount = 0;
            IncapBonusHydrationCount = 0;
            PositiveMultHydrationCount = 0;
            NegativeMultHydrationCount = 0;
            RepairMultHydrationCount = 0;
            ResurrectWardedHydrationCount = 0;
            MaxConcurrentGetEntity = 0;
            MaxConcurrentUpdateProperties = 0;
        }

        public void SetPartyMembers(IEnumerable<MockActor> members)
        {
            _partyMembersList = BuildPartyMembersList(members);
        }

        private void RegisterActor(MockActor actor)
        {
            _actorsById[actor.Id] = actor;
            if (!_entityProxies.ContainsKey(actor.Id))
                _entityProxies[actor.Id] = CreateEntityProxy(actor);
        }

        private object BuildPartyMembersList(IEnumerable<MockActor> members)
        {
            Type partyMemberType = Sdk.GetType("VoK.Sdk.Ddo.IPartyMember")!;
            var listType = typeof(List<>).MakeGenericType(partyMemberType);
            var list = Activator.CreateInstance(listType)!;
            var addMethod = listType.GetMethod("Add")!;
            foreach (var actor in members)
            {
                RegisterActor(actor);
                addMethod.Invoke(list, new[] { CreatePartyMemberProxy(actor) });
            }
            return list;
        }

        private async Task<T?> RunDelayedEntityFetchAsync<T>(int delayMs, T? value)
        {
            int cur = Interlocked.Increment(ref _inFlightGetEntity);
            UpdateMax(ref MaxConcurrentGetEntity, cur);
            try
            {
                await Task.Delay(delayMs).ConfigureAwait(false);
                return value;
            }
            finally
            {
                Interlocked.Decrement(ref _inFlightGetEntity);
            }
        }

        private static void UpdateMax(ref int target, int candidate)
        {
            int initial;
            while ((initial = Volatile.Read(ref target)) < candidate)
            {
                if (Interlocked.CompareExchange(ref target, candidate, initial) == initial)
                    break;
            }
        }

        public async Task RaisePartyConnectionChangedAsync(ulong id, bool connected)
        {
            foreach (var h in PartyConnectionHandlers)
                await h(id, connected);
        }

        public async Task RaiseSdkKeyDownAsync(int vk, bool ctrl, bool shift, bool alt)
        {
            Type hkType = Sdk.GetType("VoK.Sdk.Events.HotKeyEventArgs")!;
            ConstructorInfo ctor = hkType.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .First(ci => ci.GetParameters().Length == 8);
            object args = ctor.Invoke(new object[] { vk, 0u, ctrl, shift, alt, false, false, true });
            foreach (var h in KeyDownHandlers)
            {
                await (Task)h.DynamicInvoke(args)!;
            }
        }

        public async Task InvokeChatCommandAsync(string token, string rest)
        {
            if (!ChatCommandHandlers.TryGetValue(token, out var del))
                throw new Exception($"No handler registered for /{token}");
            Type cmdType = Sdk.GetType("VoK.Sdk.Ddo.IChatCommand")!;
            object cmdProxy = CreateProxy(cmdType, (m, _) => m.Name switch
            {
                "get_Token" => token,
                "get_Rest" => rest,
                _ => null
            });
            var task = (Task)del.DynamicInvoke(cmdProxy)!;
            await task;
        }

        private object CreatePartyMemberProxy(MockActor actor)
        {
            return CreateProxy(Sdk.GetType("VoK.Sdk.Ddo.IPartyMember")!, (m, _) => m.Name switch
            {
                "get_Id" => actor.Id,
                "get_Name" => actor.Name,
                "get_HitPoints" => actor.HitPoints,
                "get_MaxHitPoints" => actor.MaxHitPoints,
                "get_SpellPoints" => actor.SpellPoints,
                "get_MaxSpellPoints" => actor.MaxSpellPoints,
                "get_IsLeader" => false,
                _ => DefaultFor(m.ReturnType)
            });
        }

        private object CreateLocationProxy(MockActor actor)
        {
            return CreateProxy(Sdk.GetType("VoK.Sdk.ILocation")!, (m, _) => m.Name switch
            {
                "get_Region" => actor.Region,
                "get_InstanceId" => actor.InstanceId,
                "get_LandblockRaw" => ((uint)actor.LandblockX << 24) | ((uint)actor.LandblockY << 16),
                "get_LandblockX" => actor.LandblockX,
                "get_LandblockY" => actor.LandblockY,
                "get_Indoors" => false,
                "get_Position" => actor.Position,
                _ => DefaultFor(m.ReturnType)
            });
        }

        private object CreateEntityProxy(MockActor actor)
        {
            Type propCollType = Sdk.GetType("VoK.Sdk.Properties.IPropertyCollection")!;
            Type enumPropType = Sdk.GetType("VoK.Sdk.Properties.IEnumProperty")!;
            Type int32PropType = Sdk.GetType("VoK.Sdk.Properties.IInt32Property")!;
            Type int64PropType = Sdk.GetType("VoK.Sdk.Properties.IInt64Property")!;
            Type floatPropType = Sdk.GetType("VoK.Sdk.Properties.IFloatProperty")!;
            Type doublePropType = Sdk.GetType("VoK.Sdk.Properties.IDoubleProperty")!;
            Type iPropType = Sdk.GetType("VoK.Sdk.Properties.IProperty")!;

            object MakeLifeProp() => CreateProxy(enumPropType, (pm, _) => pm.Name switch
            {
                "get_PropertyId" => LifeStatePropertyId,
                "get_UInt32Value" => Convert.ToUInt32(actor.LifeStateValue!),
                "get_RawValue" => actor.LifeStateValue,
                "get_Value" => actor.LifeStateValue,
                _ => DefaultFor(pm.ReturnType)
            });

            object? MakeSoulStoneProp() => actor.SoulStoneId is { } ssId
                ? CreateProxy(int64PropType, (pm, _) => pm.Name switch
                {
                    "get_PropertyId" => SoulStonePropertyId,
                    "get_Int64Value" => (long?)ssId,
                    "get_Value" => ssId,
                    _ => DefaultFor(pm.ReturnType)
                })
                : null;

            object? MakeIncapBonusProp() => actor.IncapacitatedBonus is { } bonus
                ? CreateProxy(int32PropType, (pm, _) => pm.Name switch
                {
                    "get_PropertyId" => IncapacitatedBonusPropertyId,
                    "get_Int32Value" => (int?)bonus,
                    "get_Value" => bonus,
                    _ => DefaultFor(pm.ReturnType)
                })
                : null;

            object? MakeFloatProp(uint propId, float? value) => value is float fv
                ? CreateProxy(floatPropType, (pm, _) => pm.Name switch
                {
                    "get_PropertyId" => propId,
                    "get_FloatValue" => (float?)fv,
                    "get_Value" => fv,
                    _ => DefaultFor(pm.ReturnType)
                })
                : null;

            object? MakeResurrectWardedProp() => actor.ResurrectWarded is int ward
                ? CreateProxy(int32PropType, (pm, _) => pm.Name switch
                {
                    "get_PropertyId" => DeathIsResurrectWardedPropertyId,
                    "get_Int32Value" => (int?)ward,
                    "get_Value" => ward,
                    _ => DefaultFor(pm.ReturnType)
                })
                : null;

            object? MakeIntProp(uint pid, int? val) => val is int v
                ? CreateProxy(int32PropType, (pm, _) => pm.Name switch
                {
                    "get_PropertyId" => pid,
                    "get_Int32Value" => (int?)v,
                    "get_Value" => v,
                    _ => DefaultFor(pm.ReturnType)
                })
                : null;

            Type bitFieldPropType = Sdk.GetType("VoK.Sdk.Properties.IBitFieldProperty")!;
            object? MakeGenusProp() => actor.CreatureGenus is ulong g
                ? CreateProxy(bitFieldPropType, (pm, _) => pm.Name switch
                {
                    "get_PropertyId" => CreatureGenusPropertyId,
                    "get_RawValue" => (long?)unchecked((long)g),
                    "get_Value" => g,
                    _ => DefaultFor(pm.ReturnType)
                })
                : null;

            object? LookupProperty(uint id, bool includeWeenieStaticFallback = false)
            {
                if (actor.DoubleProps.TryGetValue(id, out double dv))
                {
                    string? pName = actor.DoublePropNames.TryGetValue(id, out string? dn) ? dn : null;
                    return CreateProxy(doublePropType, (pm, _) => pm.Name switch
                    {
                        "get_PropertyId" => id,
                        "get_PropertyName" => pName,
                        "get_DoubleValue" => (double?)dv,
                        "get_Value" => dv,
                        _ => DefaultFor(pm.ReturnType)
                    });
                }
                if (actor.FloatProps.TryGetValue(id, out float fv))
                {
                    return CreateProxy(floatPropType, (pm, _) => pm.Name switch
                    {
                        "get_PropertyId" => id,
                        "get_FloatValue" => (float?)fv,
                        "get_Value" => fv,
                        _ => DefaultFor(pm.ReturnType)
                    });
                }
                if (actor.IntProps.TryGetValue(id, out int iv))
                {
                    return CreateProxy(int32PropType, (pm, _) => pm.Name switch
                    {
                        "get_PropertyId" => id,
                        "get_Int32Value" => (int?)iv,
                        "get_Value" => iv,
                        _ => DefaultFor(pm.ReturnType)
                    });
                }

                object? dynamicHit = id switch
                {
                    LifeStatePropertyId => MakeLifeProp(),
                    SoulStonePropertyId => MakeSoulStoneProp(),
                    IncapacitatedBonusPropertyId => MakeIncapBonusProp(),
                    PositiveDamageVulnerabilityPropertyId => MakeFloatProp(PositiveDamageVulnerabilityPropertyId, actor.PositiveHealingMultiplier),
                    NegativeDamageVulnerabilityPropertyId => MakeFloatProp(NegativeDamageVulnerabilityPropertyId, actor.NegativeHealingMultiplier),
                    RepairDamageVulnerabilityPropertyId => MakeFloatProp(RepairDamageVulnerabilityPropertyId, actor.RepairHealingMultiplier),
                    HealingAmplificationPositivePropertyId => MakeIntProp(HealingAmplificationPositivePropertyId, actor.PositiveHealingAmp),
                    HealingAmplificationNegativePropertyId => MakeIntProp(HealingAmplificationNegativePropertyId, actor.NegativeHealingAmp),
                    HealingAmplificationRepairPropertyId => MakeIntProp(HealingAmplificationRepairPropertyId, actor.RepairHealingAmp),
                    CreatureGenusPropertyId => MakeGenusProp(),
                    NegativeNoReductionPropertyId => MakeIntProp(NegativeNoReductionPropertyId, actor.NegativeNoReduction),
                    DeathIsResurrectWardedPropertyId => MakeResurrectWardedProp(),
                    _ => null
                };
                if (dynamicHit is not null || !includeWeenieStaticFallback || !actor.SimulateWeenieStaticRepairTrap)
                    return dynamicHit;

                // Simulates live DDO base Player template (0x79000054) leaking RepairVuln=1.0 via IEntity.GetProperty!
                return id switch
                {
                    PositiveDamageVulnerabilityPropertyId => MakeFloatProp(PositiveDamageVulnerabilityPropertyId, 1.0f),
                    NegativeDamageVulnerabilityPropertyId => MakeFloatProp(NegativeDamageVulnerabilityPropertyId, 1.0f),
                    RepairDamageVulnerabilityPropertyId => MakeFloatProp(RepairDamageVulnerabilityPropertyId, 1.0f),
                    _ => null
                };
            }

            object propColl = CreateProxy(propCollType, (cm, cargs) =>
            {
                if (cm.Name == "GetProperty" && cargs is { Length: 1 })
                    return LookupProperty((uint)cargs[0]!);
                if (cm.Name == "get_Properties")
                {
                    var listType = typeof(List<>).MakeGenericType(iPropType);
                    var list = Activator.CreateInstance(listType)!;
                    var add = listType.GetMethod("Add")!;
                    add.Invoke(list, new[] { MakeLifeProp() });
                    if (MakeSoulStoneProp() is { } ss) add.Invoke(list, new[] { ss });
                    if (MakeIncapBonusProp() is { } inc) add.Invoke(list, new[] { inc });
                    if (MakeFloatProp(PositiveDamageVulnerabilityPropertyId, actor.PositiveHealingMultiplier) is { } pos) add.Invoke(list, new[] { pos });
                    if (MakeFloatProp(NegativeDamageVulnerabilityPropertyId, actor.NegativeHealingMultiplier) is { } neg) add.Invoke(list, new[] { neg });
                    if (MakeFloatProp(RepairDamageVulnerabilityPropertyId, actor.RepairHealingMultiplier) is { } rep) add.Invoke(list, new[] { rep });
                    if (MakeResurrectWardedProp() is { } rw) add.Invoke(list, new[] { rw });
                    foreach (var dkv in actor.DoubleProps)
                    {
                        if (LookupProperty(dkv.Key) is { } dpObj)
                            add.Invoke(list, new[] { dpObj });
                    }
                    if (actor.InstanceGrantedFeatDids.Count > 0)
                    {
                        Type arrPropType = Sdk.GetType("VoK.Sdk.Properties.IArrayProperty")!;
                        Type u32PropType = Sdk.GetType("VoK.Sdk.Properties.IUInt32Property")!;
                        var featList = Activator.CreateInstance(listType)!;
                        foreach (uint fdid in actor.InstanceGrantedFeatDids)
                        {
                            uint captured = fdid;
                            object fitem = CreateProxy(u32PropType, (pm, _) => pm.Name switch
                            {
                                "get_PropertyId" => 0x10001516u,
                                "get_UInt32Value" => (uint?)captured,
                                "get_Value" => captured,
                                _ => DefaultFor(pm.ReturnType)
                            });
                            add.Invoke(featList, new[] { fitem });
                        }
                        object grantedArr = CreateProxy(arrPropType, (am, _) => am.Name switch
                        {
                            "get_PropertyId" => 0x10001510u,
                            "get_Properties" => featList,
                            _ => DefaultFor(am.ReturnType)
                        });
                        add.Invoke(list, new[] { grantedArr });
                    }
                    return list;
                }
                return DefaultFor(cm.ReturnType);
            });

            return CreateProxy(Sdk.GetType("VoK.Sdk.IEntity")!, (m, args) => m.Name switch
            {
                "get_InstanceId" => actor.Id,
                "get_Name" => actor.Name,
                "get_IsDeleted" => actor.IsDeleted,
                "get_HitPoints_Current" => (int?)actor.HitPoints,
                "get_HitPoints_Max" => (int?)actor.MaxHitPoints,
                "get_HitPoints_Temp" => (int?)actor.TempHitPoints,
                "get_SpellPoints_Current" => (int?)actor.SpellPoints,
                "get_SpellPoints_Max" => (int?)actor.MaxSpellPoints,
                "get_Location" => actor.Position.HasValue ? CreateLocationProxy(actor) : null,
                "get_Position" => actor.Position,
                "get_InstanceProperties" => propColl,
                "GetProperty" when args is { Length: 1 } => LookupProperty((uint)args[0]!, includeWeenieStaticFallback: true),
                "UpdateProperties" => HandleUpdateProperties(actor.Id, args),
                "UpdateAsync" => HandleUpdateAsync(actor.Id),
                _ => DefaultFor(m.ReturnType)
            });
        }

        private Task HandleUpdateAsync(ulong actorId)
        {
            if (actorId == ActiveSelf.Id)
            {
                Interlocked.Increment(ref SelfUpdateAsyncCount);
                if (OnSelfUpdateAsync is { } cb)
                    return cb();
            }
            return Task.CompletedTask;
        }

        private async Task HandleUpdateProperties(ulong actorId, object?[]? args)
        {
            if (args is { Length: 1 } && args[0] is IEnumerable<uint> ids)
            {
                uint[] idArr = ids.ToArray();
                if (actorId == Self.Id)
                    SelfUpdatePropertiesCalls.Add(idArr);
                var set = idArr.ToHashSet();
                if (set.Contains(LifeStatePropertyId)) Interlocked.Increment(ref LifeStateHydrationCount);
                if (set.Contains(SoulStonePropertyId)) Interlocked.Increment(ref SoulStoneHydrationCount);
                if (set.Contains(IncapacitatedBonusPropertyId)) Interlocked.Increment(ref IncapBonusHydrationCount);
                if (set.Contains(PositiveDamageVulnerabilityPropertyId)) Interlocked.Increment(ref PositiveMultHydrationCount);
                if (set.Contains(NegativeDamageVulnerabilityPropertyId)) Interlocked.Increment(ref NegativeMultHydrationCount);
                if (set.Contains(RepairDamageVulnerabilityPropertyId)) Interlocked.Increment(ref RepairMultHydrationCount);
                if (set.Contains(DeathIsResurrectWardedPropertyId)) Interlocked.Increment(ref ResurrectWardedHydrationCount);
            }

            if (WaveDelayMs > 0)
            {
                int cur = Interlocked.Increment(ref _inFlightUpdateProperties);
                UpdateMax(ref MaxConcurrentUpdateProperties, cur);
                try
                {
                    await Task.Delay(WaveDelayMs).ConfigureAwait(false);
                }
                finally
                {
                    Interlocked.Decrement(ref _inFlightUpdateProperties);
                }
            }
        }

        private static object CreateNoOpRegistrar(Type registrarType) =>
            CreateProxy(registrarType, (m, _) => DefaultFor(m.ReturnType));

        private static object FromResultTyped(Type resultType, object? value)
        {
            MethodInfo mi = typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(resultType);
            return mi.Invoke(null, new[] { value })!;
        }

        private static object? DefaultFor(Type t)
        {
            if (t == typeof(void)) return null;
            if (t == typeof(Task)) return Task.CompletedTask;
            if (t.IsValueType) return Activator.CreateInstance(t);
            return null;
        }

        private static object CreateProxy(Type interfaceType, Func<MethodInfo, object?[]?, object?> handler)
        {
            MethodInfo create = typeof(DispatchProxy).GetMethod(nameof(DispatchProxy.Create), Type.EmptyTypes)!
                .MakeGenericMethod(interfaceType, typeof(DynamicMockProxy));
            object proxy = create.Invoke(null, null)!;
            ((DynamicMockProxy)proxy).Handler = handler;
            return proxy;
        }
    }

    public class DynamicMockProxy : DispatchProxy
    {
        public Func<MethodInfo, object?[]?, object?>? Handler { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is null || Handler is null) return null;
            return Handler(targetMethod, args);
        }
    }

    // Minimal Windows WinVerifyTrust P/Invoke (only executed when OperatingSystem.IsWindows()).
    private static int WinVerifyTrustFile(string filePath)
    {
        var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        IntPtr filePtr = Marshal.StringToCoTaskMemUni(filePath);
        IntPtr fileInfoPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<WinTrustFileInfo>());
        try
        {
            var fileInfo = new WinTrustFileInfo
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
                pcwszFilePath = filePtr,
                hFile = IntPtr.Zero,
                pgKnownSubject = IntPtr.Zero
            };
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);

            var data = new WinTrustData
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
                dwUIChoice = 2, // WTD_UI_NONE
                fdwRevocationChecks = 0, // WTD_REVOKE_NONE
                dwUnionChoice = 1, // WTD_CHOICE_FILE
                pFile = fileInfoPtr,
                dwStateAction = 1, // WTD_STATEACTION_VERIFY
                dwProvFlags = 0x00001000 // WTD_CACHE_ONLY_URL_RETRIEVAL
            };

            int result = WinVerifyTrust(IntPtr.Zero, ref action, ref data);
            data.dwStateAction = 2; // WTD_STATEACTION_CLOSE
            _ = WinVerifyTrust(IntPtr.Zero, ref action, ref data);
            return result;
        }
        finally
        {
            Marshal.FreeCoTaskMem(fileInfoPtr);
            Marshal.FreeCoTaskMem(filePtr);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustFileInfo
    {
        public uint cbStruct;
        public IntPtr pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(IntPtr hwnd, [In] ref Guid pgActionID, [In, Out] ref WinTrustData pWVTData);
}
