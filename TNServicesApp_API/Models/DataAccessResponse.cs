using System.Text.Json.Serialization;

namespace TNServicesApp_API.Models
{
    // 1. The generic response for DTOs
    public class DataAccessResponse<T>
    {
        [JsonPropertyName("outStatus")]
        public string? OutStatus { get; set; }

        [JsonPropertyName("outJSON")]
        public T? OutJSON { get; set; }
    }

    // 2. A simple response for when you only need to send a message (e.g. Logout)
    public class MessageResponse
    {
        [JsonPropertyName("message")]
        public string Message { get; set; } = string.Empty;
    }
}