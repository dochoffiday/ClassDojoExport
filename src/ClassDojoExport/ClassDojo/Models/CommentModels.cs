using System.Text.Json.Serialization;

namespace ClassDojoExport.ClassDojo.Models;

public sealed class CommentsResponse
{
    [JsonPropertyName("_items")]
    public List<StoryComment> Items { get; set; } = [];
}

public sealed class StoryComment
{
    [JsonPropertyName("firstName")]
    public string? FirstName { get; set; }

    [JsonPropertyName("lastName")]
    public string? LastName { get; set; }

    [JsonPropertyName("avatarURL")]
    public string? AvatarUrl { get; set; }

    [JsonPropertyName("body")]
    public string? Body { get; set; }

    [JsonPropertyName("commentedAt")]
    public DateTimeOffset CommentedAt { get; set; }

    [JsonPropertyName("deleted")]
    public bool Deleted { get; set; }
}
