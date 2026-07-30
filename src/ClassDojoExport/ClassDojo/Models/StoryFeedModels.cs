using System.Text.Json.Serialization;

namespace ClassDojoExport.ClassDojo.Models;

public sealed class StoryFeedResponse
{
    [JsonPropertyName("_items")]
    public List<StoryFeedItem> Items { get; set; } = [];

    [JsonPropertyName("_links")]
    public StoryFeedLinks? Links { get; set; }
}

public sealed class StoryFeedLinks
{
    [JsonPropertyName("next")]
    public StoryFeedLink? Next { get; set; }
}

public sealed class StoryFeedLink
{
    [JsonPropertyName("href")]
    public string? Href { get; set; }
}

public sealed class StoryFeedItem
{
    [JsonPropertyName("_id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("time")]
    public DateTimeOffset Time { get; set; }

    [JsonPropertyName("type")]
    public string? Type { get; set; }

    [JsonPropertyName("senderName")]
    public string? SenderName { get; set; }

    [JsonPropertyName("headerSubtext")]
    public string? ClassName { get; set; }

    [JsonPropertyName("likeCount")]
    public int LikeCount { get; set; }

    [JsonPropertyName("commentCount")]
    public int CommentCount { get; set; }

    [JsonPropertyName("tags")]
    public List<StoryTag> Tags { get; set; } = [];

    [JsonPropertyName("contents")]
    public StoryContents? Contents { get; set; }
}

/// <summary>
/// A student tagged on a post (e.g. an individual portfolio entry). "tags" is an array of
/// these objects, not plain strings, whenever a post is tied to a specific child.
/// </summary>
public sealed class StoryTag
{
    [JsonPropertyName("_id")]
    public string? Id { get; set; }

    [JsonPropertyName("type")]
    public string? Type { get; set; }

    [JsonPropertyName("firstName")]
    public string? FirstName { get; set; }

    [JsonPropertyName("lastName")]
    public string? LastName { get; set; }
}

public sealed class StoryContents
{
    [JsonPropertyName("body")]
    public string? Body { get; set; }

    [JsonPropertyName("studentName")]
    public string? StudentName { get; set; }

    [JsonPropertyName("attachments")]
    public List<StoryAttachment> Attachments { get; set; } = [];
}

public sealed class StoryAttachment
{
    [JsonPropertyName("_id")]
    public string? Id { get; set; }

    [JsonPropertyName("type")]
    public string? Type { get; set; }

    [JsonPropertyName("path")]
    public string? Path { get; set; }

    [JsonPropertyName("metadata")]
    public StoryAttachmentMetadata? Metadata { get; set; }
}

public sealed class StoryAttachmentMetadata
{
    [JsonPropertyName("filename")]
    public string? Filename { get; set; }

    [JsonPropertyName("width")]
    [JsonConverter(typeof(FlexibleNullableIntConverter))]
    public int? Width { get; set; }

    [JsonPropertyName("height")]
    [JsonConverter(typeof(FlexibleNullableIntConverter))]
    public int? Height { get; set; }
}
