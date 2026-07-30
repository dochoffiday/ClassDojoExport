namespace ClassDojoExport.ClassDojo.Models;

public sealed record AttachmentMetadataRecord(string? Id, string? Type, string FileName, int? Width, int? Height, string? ThumbnailFileName);

public sealed record CommentRecord(string? Name, string? Body, DateTimeOffset CommentedAt, string? AvatarUrl);

/// <summary>
/// An attachment that looked like it might be a video, saved with full raw JSON for manual
/// review - the exact schema ClassDojo uses for video attachments hasn't been confirmed yet.
/// </summary>
public sealed record FlaggedAttachmentRecord(
    string PostId,
    DateTimeOffset PostTimeUtc,
    string? SenderName,
    string Reason,
    StoryAttachment Attachment);

public sealed record PostMetadataRecord(
    string Id,
    DateTimeOffset TimeUtc,
    string? SenderName,
    string? ClassName,
    string? HeaderAvatarUrl,
    bool IsPrivate,
    string? Body,
    string? StudentName,
    List<string> Tags,
    int LikeCount,
    int CommentCount,
    List<AttachmentMetadataRecord> Attachments,
    List<CommentRecord> Comments);
