using System.Text.Json;
using AriaTestify.Core.Models;

namespace AriaTestify.LiveMonitor.Services;

internal static class UiaWorkerHost
{
    private static readonly object OutputGate = new();

    public static int Run(string kindValue, int ownerProcessId)
    {
        if (!Enum.TryParse<UiaEventKind>(kindValue, true, out var kind))
        {
            Write(new UiaWorkerMessage
            {
                Type = "error",
                Kind = kindValue,
                Message = $"Unknown UI Automation worker kind: {kindValue}"
            });
            return 2;
        }

        try
        {
            using var listener = new UiaEventListener(kind, ownerProcessId);
            listener.AnnouncementCaptured += (_, record) => WriteRecord(kind, record);
            listener.Start();

            Write(new UiaWorkerMessage
            {
                Type = "ready",
                Kind = kind.ToString()
            });

            // The parent writes a line when monitoring is stopped. If registration
            // hangs, the parent terminates this isolated process instead.
            Console.In.ReadLine();
            listener.Stop();
            return 0;
        }
        catch (Exception ex)
        {
            Write(new UiaWorkerMessage
            {
                Type = "error",
                Kind = kind.ToString(),
                Message = FlattenException(ex)
            });
            return 1;
        }
    }

    private static void WriteRecord(UiaEventKind kind, AnnouncementRecord record)
    {
        Write(new UiaWorkerMessage
        {
            Type = "record",
            Kind = kind.ToString(),
            Record = record
        });
    }

    private static void Write(UiaWorkerMessage message)
    {
        var json = JsonSerializer.Serialize(message);
        lock (OutputGate)
        {
            Console.Out.WriteLine(json);
            Console.Out.Flush();
        }
    }

    private static string FlattenException(Exception exception)
    {
        var messages = new List<string>();
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (!string.IsNullOrWhiteSpace(current.Message) &&
                !messages.Contains(current.Message, StringComparer.OrdinalIgnoreCase))
            {
                messages.Add(current.Message.Trim());
            }
        }

        return messages.Count == 0 ? exception.GetType().Name : string.Join(" -> ", messages);
    }
}
