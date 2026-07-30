namespace ClassDojoExport.ClassDojo.Models;

public sealed record AttachmentMetadataRecord(string? Id, string? Type, string FileName, int? Width, int? Height);

public sealed record PostMetadataRecord(
    string Id,
    DateTimeOffset TimeUtc,
    string? SenderName,
    string? ClassName,
    string? Body,
    string? StudentName,
    List<string> Tags,
    int LikeCount,
    int CommentCount,
    List<AttachmentMetadataRecord> Attachments);
