using KindleHub.Client.Diagnostics;
using KindleHub.Client.Media;
using KindleHub.Core;
using Microsoft.Extensions.Logging;

namespace KindleHub.Tests;

/// <summary>What lands on the clipboard for each message shape. The wire
/// strings are built through the same ChatMedia encoders the composers use,
/// so a format change breaks these tests rather than shipping garbage to the
/// clipboard.</summary>
public class MessageCopyTextTests
{
    [Fact]
    public void PlainTextCopiesVerbatim()
    {
        Assert.Equal("hello world", MessageCopyText.For("hello world"));
        Assert.Equal(CopyKind.Text, MessageCopyText.KindOf("hello world"));
    }

    [Fact]
    public void PollCopiesQuestionAndOptionsAsAReadableList()
    {
        var wire = ChatMedia.EncodePoll(new() { Id = "p1", Question = "Lunch?", Options = ["Pizza", "Soup\nSalad"], Open = true });
        var text = MessageCopyText.For(wire, out var kind);
        Assert.Equal(CopyKind.Poll, kind);
        // An option's embedded newline must not forge extra list lines.
        Assert.Equal("Lunch?\n• Pizza\n• Soup Salad", text);
    }

    [Fact]
    public void StickerCopiesItsLabelNotTheWire()
    {
        var text = MessageCopyText.For(ChatMedia.EncodeSticker("like"), out var kind);
        Assert.Equal(CopyKind.Sticker, kind);
        Assert.Equal("[Sticker · Thumbs up]", text);
    }

    [Fact]
    public void AppShareCopiesTheRawShareCodeForAppStoreImport()
    {
        var wire = ChatMedia.EncodeAppShare(new() { ShareId = "app", Label = "Example", Html = "<p>hi</p>" });
        var text = MessageCopyText.For(wire, out var kind);
        Assert.Equal(CopyKind.AppShare, kind);
        // Verbatim: the App Store import takes pasted KHAPP1 text.
        Assert.Equal(wire, text);
    }

    [Fact]
    public void StoryCopiesSettingAndLines()
    {
        var wire = ChatMedia.EncodeStory(new()
        {
            Setting = "Space", Theme = "Mystery",
            Log = [new() { Role = "user", Text = "Hello\nworld" }, new() { Role = "ai", Text = "Hi" }]
        });
        var text = MessageCopyText.For(wire, out var kind);
        Assert.Equal(CopyKind.Story, kind);
        Assert.Equal("[Story] Space — Mystery\nuser: Hello world\nai: Hi", text);
    }

    [Fact]
    public void FlipbookCopyDescribesTheAnimation()
    {
        var wire = ChatMedia.EncodeFlipbook(new() { Name = "Bounce", Width = 8, Height = 8, Fps = 6, Frames = ["ff"] });
        var text = MessageCopyText.For(wire, out var kind);
        Assert.Equal(CopyKind.Flipbook, kind);
        Assert.Equal("[Flipbook] Bounce — 8×8 grid, 1 frame, 6 fps", text);
    }

    [Fact]
    public void ImageMessagesAreFlaggedSoTheCallerCanRefuse()
    {
        Assert.Equal(CopyKind.Image, MessageCopyText.KindOf("KHIMG1:data:image/png;base64,AAAA"));
        Assert.Equal("", MessageCopyText.For("KHIMG1:data:image/png;base64,AAAA"));
    }
}

/// <summary>DebugLog is a shared static, so all its tests live in one class —
/// xUnit runs classes in parallel but tests inside a class sequentially, and
/// each test starts from a cleared buffer via the constructor below.</summary>
public class DebugLogTests
{
    public DebugLogTests()
    {
        DebugLog.Clear();
        DebugLog.EchoToConsole = false;
    }

    [Fact]
    public void RingBufferCapsAtCapacityAndDropsTheOldest()
    {
        for (var i = 0; i < DebugLog.Capacity + 250; i++)
            DebugLog.Info("test", "entry " + i);
        Assert.Equal(DebugLog.Capacity, DebugLog.Count);
        var snapshot = DebugLog.Snapshot();
        Assert.Equal("entry 250", snapshot[0].Message);
        Assert.Equal("entry " + (DebugLog.Capacity + 249), snapshot[^1].Message);
    }

    [Fact]
    public void ErrorAndWarningTalliesTrackTheBuffer()
    {
        DebugLog.Warn("test", "w1");
        DebugLog.Error("test", "e1");
        DebugLog.Warn("test", "w2");
        Assert.Equal(1, DebugLog.ErrorCount);
        Assert.Equal(2, DebugLog.WarningCount);
        DebugLog.Clear();
        Assert.Equal(0, DebugLog.ErrorCount);
        Assert.Equal(0, DebugLog.WarningCount);
        Assert.Equal(0, DebugLog.Count);
    }

    [Fact]
    public void EntryAddedDeliversEntriesToSubscribers()
    {
        DebugLogEntry? seen = null;
        void Handler(DebugLogEntry entry) => seen = entry;
        DebugLog.EntryAdded += Handler;
        try { DebugLog.Info("test", "hello"); }
        finally { DebugLog.EntryAdded -= Handler; }
        Assert.NotNull(seen);
        Assert.Equal("hello", seen!.Value.Message);
        Assert.Equal(DebugLogLevel.Info, seen.Value.Level);
    }

    [Fact]
    public void FormatAllWritesOneLinePerEntry()
    {
        DebugLog.Info("cat", "one");
        DebugLog.Error("cat", "two");
        var lines = DebugLog.FormatAll().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Contains("[INFO] cat: one", lines[0]);
        Assert.Contains("[ERROR] cat: two", lines[1]);
    }

    [Fact]
    public void LoggerProviderMirrorsMicrosoftLogsIntoTheRing()
    {
        var provider = new DebugLogLoggerProvider();
        var logger = provider.CreateLogger("TestCategory");
        logger.LogWarning("careful");
        logger.LogError("boom");
        var text = DebugLog.FormatAll();
        Assert.Contains("[WARNING] TestCategory: careful", text);
        Assert.Contains("[ERROR] TestCategory: boom", text);
        Assert.Equal(1, DebugLog.ErrorCount);
    }
}
