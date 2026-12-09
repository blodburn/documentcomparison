namespace DocumentCompare.Avalonia.Models;

public sealed class VersionFileVm
{
    public string Label { get; set; } = "";
    public string Path { get; set; } = "";
    public string Sha256 { get; set; } = "";
    // Null for legacy path-only projects; non-null means an immutable blob was captured.
    public string? SnapshotBlobId { get; set; }
    public DateTime AddedAtUtc { get; set; } = DateTime.UtcNow;
    // Saved locally with the history project. Never apply reviewed text to
    // a different source revision, even when its filename is identical.
    public string? ApprovedPdfText { get; set; }
    public string? ApprovedPdfSha256 { get; set; }

    public string? GetApprovedPdfText() =>
        Path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) &&
        !string.IsNullOrWhiteSpace(SnapshotBlobId) &&
        string.Equals(SnapshotBlobId, Sha256, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(ApprovedPdfSha256, Sha256, StringComparison.OrdinalIgnoreCase) &&
        ApprovedPdfText is { Length: > 0 and <= 4_000_000 } &&
        !string.IsNullOrWhiteSpace(ApprovedPdfText)
            ? ApprovedPdfText : null;

    internal void SetApprovedPdfText(string text)
    {
        if (!Path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(SnapshotBlobId) ||
            !string.Equals(SnapshotBlobId, Sha256, StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(text) || text.Length > 4_000_000)
            return;
        ApprovedPdfText = text;
        ApprovedPdfSha256 = Sha256;
    }
}

public sealed class VersionHistoryProjectVm
{
    public string Name { get; set; } = "문서 버전";
    public List<VersionFileVm> Versions { get; set; } = new();
}

public sealed class VersionChangeVm
{
    public string Category { get; init; } = "내용";
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";
    // Stable engine identity, independent of display marker renumbering.
    public string? EventId { get; init; }
    public int? MarkerNumber { get; init; }
    public string? AnchorText { get; init; }
    public int? RowId { get; init; }
}
