using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using AriaTestify.Core;

var input = Console.OpenStandardInput();
var output = Console.OpenStandardOutput();
WriteBridgeLog("Native messaging host started.");

while (true)
{
    var json = ReadNativeMessage(input);
    if (json is null)
    {
        break;
    }

    var sent = await SendToDesktopAsync(json);
    WriteBridgeLog(sent ? "Message delivered to desktop pipe." : "Desktop pipe delivery failed.");
    WriteNativeMessage(output, JsonSerializer.Serialize(new { ok = sent }));
}

static string? ReadNativeMessage(Stream input)
{
    Span<byte> lengthBytes = stackalloc byte[4];
    if (!ReadExactly(input, lengthBytes))
    {
        return null;
    }

    var length = BinaryPrimitives.ReadInt32LittleEndian(lengthBytes);
    if (length <= 0 || length > 4_000_000)
    {
        return null;
    }

    var buffer = new byte[length];
    if (!ReadExactly(input, buffer))
    {
        return null;
    }

    return Encoding.UTF8.GetString(buffer);
}

static bool ReadExactly(Stream input, Span<byte> buffer)
{
    var offset = 0;
    while (offset < buffer.Length)
    {
        var count = input.Read(buffer[offset..]);
        if (count == 0)
        {
            return false;
        }
        offset += count;
    }
    return true;
}

static void WriteNativeMessage(Stream output, string json)
{
    var payload = Encoding.UTF8.GetBytes(json);
    Span<byte> lengthBytes = stackalloc byte[4];
    BinaryPrimitives.WriteInt32LittleEndian(lengthBytes, payload.Length);
    output.Write(lengthBytes);
    output.Write(payload);
    output.Flush();
}

static async Task<bool> SendToDesktopAsync(string json)
{
    try
    {
        await using var pipe = new NamedPipeClientStream(
            ".",
            PipeProtocol.PipeName,
            PipeDirection.Out,
            PipeOptions.Asynchronous);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await pipe.ConnectAsync(cancellation.Token);
        await using var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
        await writer.WriteLineAsync(json);
        return true;
    }
    catch (Exception exception)
    {
        WriteBridgeLog($"Desktop pipe error: {exception}");
        return false;
    }
}

static void WriteBridgeLog(string message)
{
    try
    {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ARIA Testify",
            "Live Monitor",
            "browser-bridge.log");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.AppendAllText(path, $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
    }
    catch
    {
        // Native-messaging stdout is reserved for the protocol; diagnostics are optional.
    }
}
