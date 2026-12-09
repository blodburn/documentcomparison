using System.Runtime.InteropServices;
using System.Text;
using OcrEngine = TesseractOCR.Engine;
using TesseractOCR.Enums;

namespace DocumentCompare.Avalonia.Engine;

internal sealed record PdfOcrReviewPage(string FileName, int PageNumber, int PageCount,
    byte[] PreviewBmp, string Text, float Confidence);

// PDFium is not thread-safe. Serialize its calls across documents and never
// retain a page or a bitmap after the owning document is disposed.
internal static class NativePdfReader
{
    private static readonly SemaphoreSlim Gate = new(1);
    private static bool _initialized;
    private const int MaxPages = 500;
    private const int MaxPageChars = 1_000_000;
    private const int MaxDocumentChars = 4_000_000;
    private const int MaxDimension = 6000;
    private const int MaxPixels = 24_000_000;

    internal static async Task<string> ReadAsync(string path, CancellationToken token,
        Func<PdfOcrReviewPage, CancellationToken, Task<string?>>? review = null)
    {
        await Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => Read(path, token, review), token).ConfigureAwait(false);
        }
        finally { Gate.Release(); }
    }

    private static string Read(string path, CancellationToken token,
        Func<PdfOcrReviewPage, CancellationToken, Task<string?>>? review)
    {
        token.ThrowIfCancellationRequested();
        if (!_initialized) { Pdf.Init(); _initialized = true; }
        var bytes = File.ReadAllBytes(path);
        var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        IntPtr document = IntPtr.Zero;
        OcrEngine? ocr = null;
        string? models = null;
        try
        {
            document = Pdf.LoadDocument(pinned.AddrOfPinnedObject(), (nuint)bytes.Length, IntPtr.Zero);
            if (document == IntPtr.Zero)
                throw new InvalidDataException("PDF를 열 수 없습니다. 암호 또는 파일 손상 여부를 확인하십시오.");
            var count = Pdf.GetPageCount(document);
            if (count < 1 || count > MaxPages)
                throw new InvalidDataException($"PDF는 1~{MaxPages}페이지까지 지원합니다.");
            var text = new StringBuilder();
            var forceOcr = Environment.GetEnvironmentVariable("DOCUMENTCOMPARE_PDF_FORCE_OCR") == "1";
            for (var i = 0; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                var page = Pdf.LoadPage(document, i);
                if (page == IntPtr.Zero)
                    throw new InvalidDataException($"PDF {i + 1}페이지를 열 수 없습니다.");
                try
                {
                    var value = ExtractText(page);
                    var objects = Pdf.CountObjects(page);
                    if (objects < 0)
                        throw new InvalidDataException($"PDF {i + 1}페이지 구조를 읽을 수 없습니다.");
                    // A truly empty PDF page has no paint objects. Otherwise
                    // absent text, replacement glyphs, or a sparse text layer
                    // over a large image require optical recognition.
                    var usable = value.Count(char.IsLetterOrDigit);
                    var hasBadGlyph = value.Contains('\uFFFD');
                    var needsOcr = objects > 0 &&
                        (forceOcr || usable == 0 || hasBadGlyph ||
                         (usable < 80 && HasLargeImage(page, objects)));
                    if (needsOcr)
                    {
                        if (ocr is null)
                        {
                            models = ExtractModels();
                            ocr = new OcrEngine(models, "kor+eng", EngineMode.LstmOnly);
                        }
                        var raster = RenderBmp(page);
                        using var image = TesseractOCR.Pix.Image.LoadFromMemory(raster);
                        using var recognized = ocr.Process(image);
                        value = recognized.Text ?? string.Empty;
                        token.ThrowIfCancellationRequested();
                        var confidence = recognized.MeanConfidence;
                        if (review is not null)
                        {
                            // Every optical result is explicitly reviewed, including low
                            // confidence pages. The dialog owns no PDFium handles.
                            value = review(new PdfOcrReviewPage(Path.GetFileName(path), i + 1,
                                count, raster, value, confidence), token).GetAwaiter().GetResult()
                                ?? throw new OperationCanceledException("OCR 검수가 취소되었습니다.");
                            token.ThrowIfCancellationRequested();
                        }
                        else if (string.IsNullOrWhiteSpace(value) || confidence < 0.55f)
                        {
                            // The unattended API must never turn an unreadable scan into a deletion.
                            throw new InvalidDataException($"PDF {i + 1}페이지 OCR 인식 결과를 검토해야 합니다.");
                        }
                    }
                    value = NativeDocumentReader.NormalizeNewlines(value).Trim();
                    if (text.Length + (long)value.Length + 1 > MaxDocumentChars)
                        throw new InvalidDataException("PDF 추출 텍스트 크기 한도를 초과했습니다.");
                    if (value.Length > 0)
                    {
                        if (text.Length > 0) text.Append('\n');
                        text.Append(value);
                    }
                }
                finally { Pdf.ClosePage(page); }
            }
            if (text.Length == 0)
                throw new InvalidDataException("PDF에서 비교할 텍스트를 찾을 수 없습니다.");
            return text.ToString();
        }
        finally
        {
            try { ocr?.Dispose(); }
            finally
            {
                try { if (models is not null) Directory.Delete(models, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                finally
                {
                    try { if (document != IntPtr.Zero) Pdf.CloseDocument(document); }
                    finally { pinned.Free(); }
                }
            }
        }
    }

    private static string ExtractText(IntPtr page)
    {
        var text = Pdf.LoadTextPage(page);
        if (text == IntPtr.Zero) throw new InvalidDataException("PDF 텍스트 레이어를 읽을 수 없습니다.");
        try
        {
            var count = Pdf.CountChars(text);
            if (count < 0 || count > MaxPageChars)
                throw new InvalidDataException("PDF 페이지 텍스트 크기 한도를 초과했습니다.");
            if (count == 0) return string.Empty;
            var buffer = Marshal.AllocHGlobal(checked((count + 1) * 2));
            try
            {
                var written = Pdf.GetText(text, 0, count, buffer);
                if (written < 0 || written > count + 1)
                    throw new InvalidDataException("PDF 텍스트 추출 길이가 올바르지 않습니다.");
                if (written == 0) return string.Empty;
                // The returned count includes the trailing UTF-16 NUL.
                return Marshal.PtrToStringUni(buffer, written - 1) ?? string.Empty;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        finally { Pdf.CloseTextPage(text); }
    }

    private static bool HasLargeImage(IntPtr page, int objects)
    {
        var area = (double)Pdf.Width(page) * Pdf.Height(page);
        if (!double.IsFinite(area) || area <= 0) return false;
        for (var i = 0; i < objects; i++)
        {
            var obj = Pdf.GetObject(page, i);
            if (obj == IntPtr.Zero || Pdf.ObjectType(obj) != 3) continue;
            if (Pdf.Bounds(obj, out var left, out var bottom, out var right, out var top) != 0 &&
                Math.Abs((double)(right - left) * (top - bottom)) >= area * 0.35)
                return true;
        }
        return false;
    }

    private static byte[] RenderBmp(IntPtr page)
    {
        var widthPoints = (double)Pdf.Width(page);
        var heightPoints = (double)Pdf.Height(page);
        if (!double.IsFinite(widthPoints) || !double.IsFinite(heightPoints) ||
            widthPoints <= 0 || heightPoints <= 0)
            throw new InvalidDataException("PDF 페이지 크기가 올바르지 않습니다.");
        var scale = Math.Min(300.0 / 72.0, Math.Min(MaxDimension / widthPoints, MaxDimension / heightPoints));
        scale = Math.Min(scale, Math.Sqrt(MaxPixels / (widthPoints * heightPoints)));
        var width = Math.Max(1, (int)Math.Floor(widthPoints * scale));
        var height = Math.Max(1, (int)Math.Floor(heightPoints * scale));
        if ((long)width * height > MaxPixels)
            throw new InvalidDataException("PDF OCR 이미지 크기 한도를 초과했습니다.");
        var bmp = Pdf.CreateBitmap(width, height, 0);
        if (bmp == IntPtr.Zero) throw new InvalidDataException("PDF OCR 이미지 생성 실패");
        try
        {
            Pdf.FillBitmap(bmp, 0, 0, width, height, 0xFFFFFFFFu);
            Pdf.Render(bmp, page, 0, 0, width, height, 0, 0x10);
            var stride = Pdf.Stride(bmp);
            var source = Pdf.Buffer(bmp);
            if (source == IntPtr.Zero || stride < width * 4)
                throw new InvalidDataException("PDF OCR 비트맵 형식 오류");
            var rowSize = checked((width * 3 + 3) & ~3);
            var pixels = checked(rowSize * height);
            using var output = new MemoryStream(checked(54 + pixels));
            using var writer = new BinaryWriter(output);
            writer.Write((ushort)0x4D42); writer.Write(54 + pixels);
            writer.Write(0); writer.Write(54);
            writer.Write(40); writer.Write(width); writer.Write(height);
            writer.Write((ushort)1); writer.Write((ushort)24);
            writer.Write(0); writer.Write(pixels);
            writer.Write((int)Math.Round(scale * 72.0 / 0.0254));
            writer.Write((int)Math.Round(scale * 72.0 / 0.0254));
            writer.Write(0); writer.Write(0);
            var src = new byte[width * 4];
            var row = new byte[rowSize];
            for (var y = height - 1; y >= 0; y--)
            {
                Marshal.Copy(IntPtr.Add(source, checked(y * stride)), src, 0, src.Length);
                for (var x = 0; x < width; x++)
                {
                    row[x * 3] = src[x * 4];
                    row[x * 3 + 1] = src[x * 4 + 1];
                    row[x * 3 + 2] = src[x * 4 + 2];
                }
                writer.Write(row);
            }
            return output.ToArray();
        }
        finally { Pdf.DestroyBitmap(bmp); }
    }

    private static string ExtractModels()
    {
        // The official, pinned models are embedded at build time. Extract
        // only model data (never a user's document) to a unique directory.
        var folder = Path.Combine(Path.GetTempPath(), "DocumentCompare-OCR-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            foreach (var language in new[] { "kor", "eng" })
            {
                var name = language + ".traineddata";
                using var stream = typeof(NativePdfReader).Assembly.GetManifestResourceStream("DocumentCompare.Ocr." + name)
                    ?? throw new InvalidOperationException("OCR 언어 데이터가 포함되지 않았습니다. OCR 지원 빌드를 사용하십시오.");
                using var file = new FileStream(Path.Combine(folder, name), FileMode.CreateNew);
                stream.CopyTo(file);
            }
            return folder;
        }
        catch
        {
            try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    private static class Pdf
    {
        private const string Library = "pdfium";
        // PDFium exports use the Windows stdcall convention on x86 and the
        // platform ABI on x64; the supported Windows publish is win-x64.
        [DllImport(Library, EntryPoint = "FPDF_InitLibrary")] internal static extern void Init();
        [DllImport(Library, EntryPoint = "FPDF_LoadMemDocument64")] internal static extern IntPtr LoadDocument(IntPtr data, nuint size, IntPtr password);
        [DllImport(Library, EntryPoint = "FPDF_GetPageCount")] internal static extern int GetPageCount(IntPtr doc);
        [DllImport(Library, EntryPoint = "FPDF_LoadPage")] internal static extern IntPtr LoadPage(IntPtr doc, int index);
        [DllImport(Library, EntryPoint = "FPDF_ClosePage")] internal static extern void ClosePage(IntPtr page);
        [DllImport(Library, EntryPoint = "FPDF_CloseDocument")] internal static extern void CloseDocument(IntPtr doc);
        [DllImport(Library, EntryPoint = "FPDFText_LoadPage")] internal static extern IntPtr LoadTextPage(IntPtr page);
        [DllImport(Library, EntryPoint = "FPDFText_CountChars")] internal static extern int CountChars(IntPtr text);
        [DllImport(Library, EntryPoint = "FPDFText_GetText")] internal static extern int GetText(IntPtr text, int start, int count, IntPtr buffer);
        [DllImport(Library, EntryPoint = "FPDFText_ClosePage")] internal static extern void CloseTextPage(IntPtr text);
        [DllImport(Library, EntryPoint = "FPDF_GetPageWidthF")] internal static extern float Width(IntPtr page);
        [DllImport(Library, EntryPoint = "FPDF_GetPageHeightF")] internal static extern float Height(IntPtr page);
        [DllImport(Library, EntryPoint = "FPDFPage_CountObjects")] internal static extern int CountObjects(IntPtr page);
        [DllImport(Library, EntryPoint = "FPDFPage_GetObject")] internal static extern IntPtr GetObject(IntPtr page, int index);
        [DllImport(Library, EntryPoint = "FPDFPageObj_GetType")] internal static extern int ObjectType(IntPtr obj);
        [DllImport(Library, EntryPoint = "FPDFPageObj_GetBounds")] internal static extern int Bounds(IntPtr obj, out float left, out float bottom, out float right, out float top);
        [DllImport(Library, EntryPoint = "FPDFBitmap_Create")] internal static extern IntPtr CreateBitmap(int width, int height, int alpha);
        [DllImport(Library, EntryPoint = "FPDFBitmap_FillRect")] internal static extern int FillBitmap(IntPtr bitmap, int left, int top, int width, int height, uint color);
        [DllImport(Library, EntryPoint = "FPDF_RenderPageBitmap")] internal static extern void Render(IntPtr bitmap, IntPtr page, int x, int y, int width, int height, int rotate, int flags);
        [DllImport(Library, EntryPoint = "FPDFBitmap_GetStride")] internal static extern int Stride(IntPtr bitmap);
        [DllImport(Library, EntryPoint = "FPDFBitmap_GetBuffer")] internal static extern IntPtr Buffer(IntPtr bitmap);
        [DllImport(Library, EntryPoint = "FPDFBitmap_Destroy")] internal static extern void DestroyBitmap(IntPtr bitmap);
    }
}
