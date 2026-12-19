using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NetHomeControl.Shared;

public static class JsonHelper
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false
    };

    public static readonly JsonSerializerOptions IndentedOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true
    };

    public static byte[] SerializeLineBytes(object payload)
    {
        string json = JsonSerializer.Serialize(payload, Options) + "\n";
        return Encoding.UTF8.GetBytes(json);
    }

    public static string SerializeLine(object payload)
    {
        return JsonSerializer.Serialize(payload, Options) + "\n";
    }
}

/// <summary>
/// Byte-level TCP stream framer for NDJSON ("\n"-delimited UTF-8 JSON frames).
/// Safely handles partial reads (fragmented packets) and sticky packets (multiple frames in one recv).
/// </summary>
public sealed class NdjsonLineBuffer
{
    private readonly List<byte> _buffer = new(4096);

    public int BufferedBytes => _buffer.Count;

    public void Append(ReadOnlySpan<byte> chunk)
    {
        if (_buffer.Count + chunk.Length > ProtocolConstants.MaxFrameBytes * 4)
        {
            throw new InvalidOperationException("Receive buffer exceeded maximum frame limit.");
        }

        for (int i = 0; i < chunk.Length; i++)
        {
            _buffer.Add(chunk[i]);
        }
    }

    public bool TryReadLine(out string line)
    {
        int nlIndex = _buffer.IndexOf((byte)'\n');
        if (nlIndex < 0)
        {
            if (_buffer.Count > ProtocolConstants.MaxFrameBytes)
            {
                throw new InvalidOperationException("Single NDJSON frame exceeded maximum allowed size.");
            }

            line = string.Empty;
            return false;
        }

        int len = nlIndex;
        if (len > 0 && _buffer[len - 1] == (byte)'\r')
        {
            len--;
        }

        byte[] raw = _buffer.GetRange(0, len).ToArray();
        _buffer.RemoveRange(0, nlIndex + 1);
        line = Encoding.UTF8.GetString(raw);
        return true;
    }
}
