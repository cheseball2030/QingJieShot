using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace CommandAShot.Windows;

// Private worker process only. The tray must not load third-party native code.
// C ABI: chromium/src/components/on_device_translation/service/translate_kit_client.h,
// translate_kit_structs.h and proto/translate_kit_api.proto. No DLL or model is distributed.
internal static unsafe class Kit
{
    private static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        @"Google\Chrome\User Data\TranslateKit");
    private const string ModelVersion = "2024.10.8.1";
    private const string LibraryVersion = "2025.11.24.0";
    private const string LibraryFile = @"TranslateKitFiles\libtranslatekit.dll";
    private static readonly string ModelRoot = Path.Combine(Root, @"models\en_zh", ModelVersion);
    private static readonly string Library = Path.Combine(Root, "lib", LibraryVersion, LibraryFile);

    // Pin the exact Google LLC Authenticode-verified Windows x64 build and the
    // installed package. Never look up an unknown successor by DLL name or PATH.
    private const string LibraryDigest = "2A19532FC6629457EC5C2553A8311F4218895F4D6A2516ECC3F0487DD159EE71";
    private static readonly Dictionary<string, (int Size, string Digest)> Files = new(StringComparer.Ordinal)
    {
        [@"en_zh_dictionary\dictionary.bin"] = (3581880, "EAB51E886A79C47EE675454DD6069C10D30452FA95922E5E9289952891A244CD"),
        [@"en_zh_nmt\decoder_init_0.tflite"] = (13048, "D3C549B89774B98F87144E7709DFA334B04A5360E944CBD542A5A815250757C2"),
        [@"en_zh_nmt\decoder_step_0.tflite"] = (14574968, "DAAAE934A2EF9650B60A0397634FE9970EA790CF0CFFD25D74E95E7C04649DEF"),
        [@"en_zh_nmt\encoder_0.tflite"] = (23278704, "C597C60593966032DA1ED8292347156825F06FBC79873AA8F7CDC9FFF8356443"),
        [@"en_zh_nmt\processor_spec.pb"] = (256, "346F580F336F09ADB6055092423294F1C0D12A99057F1251F99C474C41B519D9"),
        [@"en_zh_nmt\src_spm_model.model"] = (138800, "E83DAB8069BE7C3F04A001608ECD8BFF63888FA87821A5B1600238D9B8FA37B6"),
        [@"en_zh_nmt\src_spm_model.vocab"] = (142958, "3AE3D61AAD25E86B6D6EE0C41220999D00DEC5C5B3A821B0D3980BEE34558BE1"),
        [@"en_zh_nmt\tgt_spm_model.model"] = (104472, "664EBFD89B225310858C893DC28B1FE3778775A0122C3FFC5783077DC8E8892A"),
        [@"en_zh_nmt\tgt_spm_model.vocab"] = (108574, "7F64B619EC0158A8BCFA2D879927C318DD9B546D9DE13DA04CFCB0E0AE4D47B9"),
        [@"en_zh_nmt\translation_model.pb"] = (320, "A41792B66CF6F6E819AC9258A1B16FF1AD49928836FE49FD96FE7F2882E7CDE9"),
        [@"zh_en_nmt\decoder_init_0.tflite"] = (13048, "B2081257052877FC5807254B73F5AD6493A67DAC92CC9AAE9477C8456150A7E5"),
        [@"zh_en_nmt\decoder_step_0.tflite"] = (14574968, "D89E98A959F477C986F33088D34EBC3D4AB55A408A6BFB7594D0FDCBD857561C"),
        [@"zh_en_nmt\encoder_0.tflite"] = (23278704, "7E05706BA39E5635971341FC43C9EDE4DEBAF403ACBDDC2690A07F25D9562635"),
        [@"zh_en_nmt\processor_spec.pb"] = (139, "4B1CF3203403D0E0FEFE41A69D1895A0CEC121C9CC3782BD2208C59945B556BC"),
        [@"zh_en_nmt\src_spm_model.model"] = (101002, "812A8964D63073E89E3DED0E1CD56DC9C1C5656CA5CBA0E930384DEF0A2356CA"),
        [@"zh_en_nmt\src_spm_model.vocab"] = (105141, "96D79A1E278FA09EAEE5439B8BA536752A0810ACBAD0951381CE428FCB23E64D"),
        [@"zh_en_nmt\tgt_spm_model.model"] = (136677, "2BE5ECE64F306162827DD1D431125CA6A56A4FBF455FDD56547C4BC766330014"),
        [@"zh_en_nmt\tgt_spm_model.vocab"] = (140893, "7610A3BD7BAC3DE89D723818298E8F63B64E492356F9804C548460371D4D8ACE"),
        [@"zh_en_nmt\translation_model.pb"] = (320, "7562F38186D4900F2EAA52240032E77810318D70C2569C1673F6006ABB2BEAB9"),
    };

    internal static bool IsInstalled => RuntimeInformation.ProcessArchitecture == Architecture.X64
        && File.Exists(Library) && File.Exists(Path.Combine(ModelRoot, @"en_zh_nmt\translation_model.pb"))
        && File.Exists(Path.Combine(ModelRoot, @"zh_en_nmt\translation_model.pb"));

    // Metadata only. A successful probe is not authorization to load anything.
    // The isolated worker verifies every digest below before calling the DLL.
    internal static string? PackageIssue() => CheckLayout(Root);

    internal static string? CheckLayout(string root)
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64)
            return "离线翻译仅支持 Windows x64。";
        if (!Directory.Exists(root)) return "尚未安装 Chrome 中英离线翻译组件。";
        ValidatePath(root);
        string? CheckVersion(string parent, string expected, string name)
        {
            if (!Directory.Exists(parent)) return $"尚未安装{name}。";
            ValidatePath(parent);
            string folder = Path.Combine(parent, expected);
            if (Directory.Exists(folder))
            {
                ValidatePath(folder);
                return null;
            }
            foreach (string candidate in Directory.EnumerateDirectories(parent))
                if (Version.TryParse(Path.GetFileName(candidate), out _))
                    return $"{name}版本不兼容，需 {expected}。";
            return $"尚未安装{name}。";
        }

        string engine = Path.Combine(root, "lib");
        string models = Path.Combine(root, @"models\en_zh");
        var error = CheckVersion(engine, LibraryVersion, "离线翻译引擎");
        if (error != null) return error;
        if (!File.Exists(Path.Combine(engine, LibraryVersion, LibraryFile))) return "离线翻译引擎文件缺失。";
        error = CheckVersion(models, ModelVersion, "中英语言包");
        if (error != null) return error;
        foreach (string file in Files.Keys)
            if (!File.Exists(Path.Combine(models, ModelVersion, file))) return "中英语言包文件缺失，请检查 Chrome 语言包。";
        return null;
    }

    internal sealed class UnsafePathException : IOException { }
    internal sealed class IntegrityException : IOException
    {
        internal bool Engine { get; }
        internal IntegrityException(bool engine) => Engine = engine;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern nint LoadLibraryExW(string path, nint file, uint flags);

    private static void ValidatePath(string path)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } parent) ValidatePath(parent);
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new UnsafePathException();
    }

    private static FileStream OpenVerified(string path, int size, string digest)
    {
        ValidatePath(path);
        // Hold a read lock until the DLL has been loaded or the model fully read.
        FileStream file = File.OpenRead(path);
        try
        {
            if (file.Length != size || Convert.ToHexString(SHA256.HashData(file)) != digest)
                throw new IntegrityException(path == Library);
            file.Position = 0;
            return file;
        }
        catch { file.Dispose(); throw; }
    }

    // The storage backend only sees verified immutable package bytes. A handle
    // is a one-based array index, never an arbitrary caller-supplied pointer.
    private static readonly Dictionary<string,int> Handles = new(StringComparer.Ordinal);
    private static readonly List<byte[]> Blobs = new();
    private static readonly object Gate = new();
    private static string? _result;

    private static void LoadModels(bool fromEnglish)
    {
        string unused = fromEnglish ? "zh_en_nmt\\" : "en_zh_nmt\\";
        foreach (var (name, info) in Files)
        {
            using var file = OpenVerified(Path.Combine(ModelRoot, name), info.Size, info.Digest);
            if (name.StartsWith(unused, StringComparison.Ordinal)) continue;
            var data = GC.AllocateUninitializedArray<byte>(info.Size, pinned: true);
            file.ReadExactly(data);
            Blobs.Add(data);
            Handles.Add(name, Blobs.Count);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Buffer
    {
        public readonly byte* Data;
        public readonly nuint Size;
        public Buffer(byte* data, int count) { Data = data; Size = (nuint)count; }
    }

    private static string Name(byte* data, nuint size)
    {
        if (data == null || size > 256) return "";
        var path = Encoding.UTF8.GetString(data, (int)size).Replace('/', '\\');
        return path.StartsWith(@"X:\0\", StringComparison.Ordinal) ? path[5..] : "";
    }

    [UnmanagedCallersOnly]
    private static byte Exists(byte* data, nuint size, byte* folder, nint context)
    {
        try
        {
            string name = Name(data, size);
            bool isDir = name is "en_zh_dictionary" or "en_zh_nmt" or "zh_en_nmt";
            if (folder != null) *folder = (byte)(isDir ? 1 : 0);
            return (byte)(isDir || Handles.ContainsKey(name) ? 1 : 0);
        }
        catch { return 0; }
    }

    [UnmanagedCallersOnly]
    private static nint Open(byte* data, nuint size, nint context)
    {
        try { return Handles.GetValueOrDefault(Name(data, size)); }
        catch { return 0; }
    }

    [UnmanagedCallersOnly]
    private static void Close(nint handle, nint context) { } // Shared for the worker's lifetime.

    [UnmanagedCallersOnly]
    private static nint Data(nint handle, nint context)
    {
        if (handle <= 0 || handle > Blobs.Count) return 0;
        fixed (byte* p = Blobs[(int)handle - 1]) return (nint)p; // Permanently pinned array.
    }

    [UnmanagedCallersOnly]
    private static ulong Length(nint handle, nint context) =>
        handle <= 0 || handle > Blobs.Count ? 0 : (ulong)Blobs[(int)handle - 1].Length;

    [UnmanagedCallersOnly]
    private static void Receive(Buffer text, nint context)
    {
        try
        {
            _result = text.Data == null || text.Size > 1_000_000 ? null : Encoding.UTF8.GetString(text.Data, (int)text.Size);
        }
        catch { _result = null; }
    }

    internal static string[] Translate(string[] input, bool fromEnglish)
    {
        if (!IsInstalled) throw new FileNotFoundException("未找到已验证版本的 Chrome 中英离线翻译组件。");
        lock (Gate)
        {
            using var file = OpenVerified(Library, 19_339_416, LibraryDigest);
            nint lib = 0;
            try
            {
                LoadModels(fromEnglish);
                const uint searchSystem32 = 0x00000800;
                lib = LoadLibraryExW(Library, 0, searchSystem32);
                if (lib == 0) throw new InvalidOperationException("无法加载离线翻译组件。");
                return Run(lib, input, fromEnglish);
            }
            finally
            {
                if (lib != 0) NativeLibrary.Free(lib);
                Handles.Clear();
                Blobs.Clear();
                _result = null;
            }
        }
    }

    private static string[] Run(nint lib, string[] input, bool fromEnglish)
    {
        nint Fn(string name) => NativeLibrary.GetExport(lib, name);
        var init = (delegate* unmanaged<
            delegate* unmanaged<byte*,nuint,byte*,nint,byte>, delegate* unmanaged<byte*,nuint,nint,nint>,
            delegate* unmanaged<nint,nint,void>, delegate* unmanaged<nint,nint,nint>,
            delegate* unmanaged<nint,nint,ulong>, nint,void>)Fn("InitializeStorageBackend");
        var create = (delegate* unmanaged<nint>)Fn("CreateTranslateKit");
        var destroy = (delegate* unmanaged<nint,void>)Fn("DeleteTranslateKit");
        var configure = (delegate* unmanaged<nint,Buffer,byte>)Fn("TranslateKitSetLanguagePackages");
        var openTranslator = (delegate* unmanaged<nint,Buffer,Buffer,nint>)Fn("TranslateKitCreateTranslator");
        var closeTranslator = (delegate* unmanaged<nint,void>)Fn("DeleteTranslator");
        var translate = (delegate* unmanaged<nint,Buffer,delegate* unmanaged<Buffer,nint,void>,nint,byte>)Fn("TranslatorTranslate");

        init(&Exists, &Open, &Close, &Data, &Length, 0);
        nint kit = create();
        if (kit == 0) throw new InvalidOperationException("离线引擎初始化失败。");
        try
        {
            // One protobuf package entry containing "en", "zh", and virtual root X:\0.
            byte[] config = { 10,14, 10,2,101,110, 18,2,122,104, 26,4,88,58,92,48 };
            fixed (byte* ptr = config)
                if (configure(kit, new Buffer(ptr, config.Length)) == 0)
                    throw new InvalidDataException("离线语言包初始化失败。");
            nint translator;
            fixed (byte* en = "en"u8, zh = "zh"u8)
                translator = openTranslator(kit, new Buffer(fromEnglish ? en : zh, 2), new Buffer(fromEnglish ? zh : en, 2));
            if (translator == 0) throw new InvalidOperationException("无法启动中英离线翻译。");
            try
            {
                var result = new string[input.Length];
                for (int i = 0; i < input.Length; i++)
                {
                    if (string.IsNullOrWhiteSpace(input[i])) { result[i] = input[i]; continue; }
                    byte[] text = Encoding.UTF8.GetBytes(input[i]);
                    _result = null;
                    fixed (byte* bytes = text)
                    {
                        if (translate(translator, new Buffer(bytes, text.Length), &Receive, 0) == 0 || string.IsNullOrWhiteSpace(_result))
                            throw new InvalidOperationException($"第 {i + 1} 行未能生成离线译文。");
                    }
                    result[i] = _result;
                }
                return result;
            }
            finally { closeTranslator(translator); }
        }
        finally { destroy(kit); }
    }
}
