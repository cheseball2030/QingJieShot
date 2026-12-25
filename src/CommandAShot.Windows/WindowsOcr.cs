using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace CommandAShot.Windows;

/// <summary>Minimal WinRT projection for Windows.Media.Ocr, using the fixed Windows SDK
/// ABI for each interface. All COM objects are scoped to one worker invocation.</summary>
internal static unsafe class WindowsOcr
{
    [DllImport("combase.dll")] private static extern int RoInitialize(int type);
    [DllImport("combase.dll")] private static extern void RoUninitialize();
    [DllImport("combase.dll")] private static extern int RoGetActivationFactory(nint name, in Guid iid, out nint factory);
    [DllImport("combase.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int WindowsCreateString(string source, int length, out nint value);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(nint value);
    [DllImport("combase.dll")] private static extern char* WindowsGetStringRawBuffer(nint value, out int length);

    internal sealed class Apartment : IDisposable
    {
        private readonly int _hr;
        internal Apartment()
        {
            _hr = RoInitialize(1); // MTA. A settings dialog may already be in the STA.
            if (_hr != unchecked((int)0x80010106)) Check(_hr);
        }
        public void Dispose() { if (_hr >= 0) RoUninitialize(); }
    }

    private static void Check(int hr) => Marshal.ThrowExceptionForHR(hr);

    // Slots 0–5 are IUnknown and IInspectable. Each factory is requested by exact IID.
    internal sealed class Com : IDisposable
    {
        internal nint Ptr { get; private set; }
        internal nint this[int slot] => Ptr == 0 ? throw new InvalidOperationException("Windows OCR 不可用") : (*(nint**)Ptr)[slot];
        internal Com(nint value) { Ptr = value; }
        public void Dispose()
        {
            if (Ptr != 0) Marshal.Release(Ptr);
            Ptr = 0;
        }

        internal Com Query(Guid iid)
        {
            Check(Marshal.QueryInterface(Ptr, ref iid, out nint p));
            return new Com(p);
        }

        internal Com Object(int slot)
        {
            nint value;
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)this[slot])(Ptr, &value));
            return new Com(value);
        }

        internal Com Call(int slot, nint argument)
        {
            nint value;
            Check(((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)this[slot])(Ptr, argument, &value));
            return new Com(value);
        }

        internal int Number(int slot)
        {
            int value;
            Check(((delegate* unmanaged[Stdcall]<nint, int*, int>)this[slot])(Ptr, &value));
            return value;
        }

        internal string Text(int slot)
        {
            nint value;
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)this[slot])(Ptr, &value));
            try
            {
                char* p = WindowsGetStringRawBuffer(value, out int len);
                return len == 0 ? string.Empty : new string(p, 0, len);
            }
            finally { WindowsDeleteString(value); }
        }

        internal Com At(int i)
        {
            nint value;
            Check(((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)this[6])(Ptr, i, &value));
            return new Com(value);
        }
    }

    private static Com Factory(string name, string iid)
    {
        Check(WindowsCreateString(name, name.Length, out nint key));
        try
        {
            Check(RoGetActivationFactory(key, new Guid(iid), out nint result));
            return new Com(result);
        }
        finally { WindowsDeleteString(key); }
    }

    public static Com Statics() => Factory("Windows.Media.Ocr.OcrEngine", "5bffa85a-3384-3540-9940-699120d428a8");

    internal static Com Preferred(Com statics, string tag)
    {
        using var factory = Factory("Windows.Globalization.Language", "9b0252ac-0c27-44f8-b792-9793fb66c63e");
        Check(WindowsCreateString(tag, tag.Length, out nint name));
        try
        {
            using var language = factory.Call(6, name);
            return statics.Call(9, language.Ptr);
        }
        finally { WindowsDeleteString(name); }
    }

    internal static Com SoftwareBitmap(Bitmap image)
    {
        // IBufferByteAccess exposes the owned buffer. SoftwareBitmap copies it before disposal.
        using var bufferFactory = Factory("Windows.Storage.Streams.Buffer", "71af914d-c10f-484b-bc50-14bc623b3a27");
        int stride = checked(image.Width * 4), bytes = checked(stride * image.Height);
        nint result;
        Check(((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)bufferFactory[6])(bufferFactory.Ptr, bytes, &result));
        using var buffer = new Com(result);
        using var access = buffer.Query(new Guid("905a0fef-bc53-11df-8c49-001e4fc686da"));
        byte* destination;
        Check(((delegate* unmanaged[Stdcall]<nint, byte**, int>)access[3])(access.Ptr, &destination));
        if (destination == null || buffer.Number(6) < bytes) throw new InvalidOperationException("Windows OCR 缓冲区分配失败");
        var data = image.LockBits(new Rectangle(Point.Empty, image.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            if (Math.Abs((long)data.Stride) < stride) throw new ArgumentException("截图行宽异常");
            for (int y = 0; y < data.Height; y++)
                Buffer.MemoryCopy((byte*)data.Scan0 + y * data.Stride, destination + y * stride, stride, stride);
        }
        finally { image.UnlockBits(data); }
        Check(((delegate* unmanaged[Stdcall]<nint, int, int>)buffer[8])(buffer.Ptr, bytes));
        using var statics = Factory("Windows.Graphics.Imaging.SoftwareBitmap", "df0385db-672f-4a9d-806e-c2442f343e86");
        // ISoftwareBitmapStatics.CreateCopyFromBuffer(IBuffer, Bgra8, width, height, Premultiplied).
        Check(((delegate* unmanaged[Stdcall]<nint, nint, int, int, int, int, nint*, int>)statics[10])
            (statics.Ptr, buffer.Ptr, 87, image.Width, image.Height, 0, &result));
        return new Com(result);
    }

    internal sealed record Word(string Text, RectangleF BoundingRect);
    internal sealed record Line(string Text, List<Word> Words);
    internal sealed record Result(string Text, string Language, List<Line> Lines);

    internal static Result Recognize(Com engine, string tag, Com bitmap, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var operation = engine.Call(6, bitmap.Ptr);
        using var info = operation.Query(new Guid("00000036-0000-0000-c000-000000000046"));
        var timer = Stopwatch.StartNew();
        while (info.Number(7) == 0)
        {
            if (token.IsCancellationRequested || timer.ElapsedMilliseconds > 15000)
            {
                ((delegate* unmanaged[Stdcall]<nint, int>)info[9])(info.Ptr); // IAsyncInfo.Cancel
                token.ThrowIfCancellationRequested();
                throw new TimeoutException("Windows OCR 超时");
            }
            Thread.Sleep(10);
        }
        token.ThrowIfCancellationRequested();
        using var result = operation.Object(8); // IAsyncOperation<OcrResult>.GetResults()
        using var lines = result.Object(6);
        int count = lines.Number(7);
        var output = new List<Line>(count);
        for (int i = 0; i < count; i++)
        {
            token.ThrowIfCancellationRequested();
            using var line = lines.At(i);
            using var words = line.Object(6);
            int size = words.Number(7);
            var row = new List<Word>(size);
            for (int j = 0; j < size; j++)
            {
                using var word = words.At(j);
                RectangleF bounds;
                Check(((delegate* unmanaged[Stdcall]<nint, RectangleF*, int>)word[6])(word.Ptr, &bounds));
                row.Add(new Word(word.Text(7), bounds));
            }
            output.Add(new Line(line.Text(7), row));
        }
        return new Result(result.Text(8), tag, output);
    }
}

