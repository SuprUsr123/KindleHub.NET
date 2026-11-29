using System.Text;
using KindleHub.Core;

namespace KindleHub.Client.Media;

/// <summary>The shape of text a Copy produces, so the status line can say
/// what actually landed on the clipboard.</summary>
public enum CopyKind { Text, Sticker, Poll, Story, Flipbook, Drawing, AppShare, Image }

/// <summary>
/// Chooses what lands on the clipboard when the reader uses Copy on a chat
/// message. Plain text copies verbatim; encoded media copies a readable
/// transcript of its payload instead of the raw wire string — copying a poll
/// or a story as `KHPOLL1:&lt;base64&gt;` noise is what the old Copy did, and it
/// is useless anywhere but the App Store's import box. The one exception is
/// deliberate: KHAPP1 app shares copy their raw code, because the App Store
/// import takes pasted KHAPP1 text and that is how an app is re-shared between
/// accounts (same as the website's share-code flow).
/// </summary>
public static class MessageCopyText
{
    /// <summary>Classify a message body without building the copy text.</summary>
    public static CopyKind KindOf(string? text)
    {
        var s = text ?? "";
        if (ChatMedia.IsImageMessage(s)) return CopyKind.Image;
        if (ChatMedia.IsAppShareMessage(s)) return CopyKind.AppShare;
        if (ChatMedia.IsStickerMessage(s)) return CopyKind.Sticker;
        if (ChatMedia.IsPollMessage(s)) return CopyKind.Poll;
        if (ChatMedia.IsStoryMessage(s)) return CopyKind.Story;
        if (ChatMedia.IsFlipbookMessage(s)) return CopyKind.Flipbook;
        if (ChatMedia.IsDrawingMessage(s)) return CopyKind.Drawing;
        return CopyKind.Text;
    }

    /// <summary>Build the clipboard text for a message body.</summary>
    public static string For(string? text) => For(text, out _);

    /// <summary>Build the clipboard text for a message body, reporting what
    /// kind of thing was copied so callers can word their status line.</summary>
    public static string For(string? text, out CopyKind kind)
    {
        kind = KindOf(text);
        var s = text ?? "";
        switch (kind)
        {
            case CopyKind.Image:
                // The caller refuses to copy photos; nothing useful to build.
                return "";
            case CopyKind.AppShare:
                // The wire string IS the share code the App Store import takes.
                return s;
            case CopyKind.Sticker:
            {
                var label = ChatMedia.TryParseStickerPrompt(s) ?? "sticker";
                return "[Sticker · " + label + "]";
            }
            case CopyKind.Poll:
            {
                var poll = ChatMedia.TryParsePoll(s);
                if (poll == null || poll.Options == null) return "[Poll]";
                var sb = new StringBuilder();
                sb.AppendLine(OneLine(poll.Question));
                foreach (var option in poll.Options)
                    sb.AppendLine("• " + OneLine(option));
                return sb.ToString().TrimEnd();
            }
            case CopyKind.Story:
            {
                var story = ChatMedia.TryParseStory(s);
                if (story?.Log == null || story.Log.Length == 0) return "[Story]";
                var sb = new StringBuilder("[Story] ").Append(story.Setting);
                if (!string.IsNullOrWhiteSpace(story.Theme)) sb.Append(" — ").Append(story.Theme);
                foreach (var line in story.Log)
                {
                    var role = string.IsNullOrWhiteSpace(line.Role) ? "ai" : line.Role.Trim();
                    sb.Append('\n').Append(role).Append(": ").Append(OneLine(line.Text));
                }
                return sb.ToString();
            }
            case CopyKind.Flipbook:
            {
                var fb = ChatMedia.TryParseFlipbook(s);
                if (fb == null) return "[Flipbook]";
                var name = string.IsNullOrWhiteSpace(fb.Name) ? "Flipbook" : OneLine(fb.Name);
                return $"[Flipbook] {name} — {fb.Width}×{fb.Height} grid, {fb.Frames.Length} frame{(fb.Frames.Length == 1 ? "" : "s")}, {fb.Fps} fps";
            }
            case CopyKind.Drawing:
            {
                var drawing = ChatMedia.TryParseDrawing(s);
                if (drawing == null) return "[Drawing]";
                var name = string.IsNullOrWhiteSpace(drawing.Name) ? "Drawing" : OneLine(drawing.Name);
                return string.IsNullOrWhiteSpace(drawing.Author)
                    ? "[Drawing] " + name
                    : $"[Drawing] {name} by {OneLine(drawing.Author)}";
            }
            default:
                return s;
        }
    }

    /// <summary>Single line, no stray control characters — poll options and
    /// story lines are free text and must not smuggle line breaks into a
    /// copy that is meant to paste as one item per line.</summary>
    private static string OneLine(string? text)
    {
        var cleaned = (text ?? "").Replace("\r", "").Replace('\n', ' ');
        return cleaned.Length == 0 ? "" : cleaned.Trim();
    }
}
