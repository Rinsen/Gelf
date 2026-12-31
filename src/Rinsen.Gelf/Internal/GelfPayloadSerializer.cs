using System.Text.Json;

namespace Rinsen.Gelf
{
    internal static class GelfPayloadSerializer
    {
        public static string Serialize(GelfPayload gelfPayload)
        {
            return JsonSerializer.Serialize(gelfPayload);
        }
    }
}