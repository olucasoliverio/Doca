using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;

namespace Doca;

/// <summary>
/// Where the standalone island can sit at the top of the screen without covering anything usable of the
/// active window (IslandFitGap): reads, with UI Automation, only what lies in the island's strip, then looks
/// for an empty stretch wide enough, as close to the preferred spot as possible.
/// <para>
/// The walk is pruned by bounding rectangle: a subtree that doesn't reach into the strip (a browser's page)
/// is never read, so a Chrome window costs ~20 elements. Text fields count only up to the end of their text
/// (the empty right part of an address bar is a fine spot), unless they have the keyboard focus (typing).
/// </para>
/// Runs on a thread pool thread: UI Automation calls are cross-process and can take tens of milliseconds.
/// </summary>
internal static class TitleGap
{
    /// <param name="CenterX">Screen x for the island's center, or null: no room anywhere.</param>
    /// <param name="CoversTyping">With no room, the island at its preferred spot would sit on a field being typed in.</param>
    public sealed record Result(int? CenterX, bool CoversTyping);

    // Controls that are there to be clicked or read. Anything else (panes, groups, title bars) is empty space
    // unless something of these kinds lies inside it.
    private static readonly HashSet<ControlType> Solid = new()
    {
        ControlType.Button, ControlType.SplitButton, ControlType.TabItem, ControlType.MenuItem, ControlType.Hyperlink,
        ControlType.CheckBox, ControlType.RadioButton, ControlType.ComboBox, ControlType.Edit, ControlType.Text,
        ControlType.Image, ControlType.ListItem, ControlType.TreeItem, ControlType.Slider, ControlType.Spinner,
        ControlType.ProgressBar, ControlType.Calendar, ControlType.DataItem, ControlType.Header, ControlType.HeaderItem,
        // Web content: links and text anywhere in it, never walked into.
        ControlType.Document,
    };

    private const int MaxElements = 400;

    public static Result? Scan(IntPtr window, Native.RECT win, int screenLeft, int screenRight, int top, int bottom, int need, int prefer, double scale)
    {
        try
        {
            var cache = new CacheRequest { TreeScope = TreeScope.Element | TreeScope.Children };
            cache.Add(AutomationElement.BoundingRectangleProperty);
            cache.Add(AutomationElement.ControlTypeProperty);
            cache.Add(AutomationElement.HasKeyboardFocusProperty);
            cache.Add(ValuePattern.ValueProperty);

            var busy = new List<(int l, int r)>();
            var typing = new List<(int l, int r)>();
            var queue = new Queue<AutomationElement>();
            queue.Enqueue(AutomationElement.FromHandle(window).GetUpdatedCache(cache));
            int seen = 0;
            while (queue.Count > 0 && seen < MaxElements)
            {
                var e = queue.Dequeue();
                foreach (AutomationElement c in e.CachedChildren)
                {
                    seen++;
                    var b = c.Cached.BoundingRectangle;
                    if (b.IsEmpty || b.Bottom <= top || b.Top >= bottom || b.Right <= screenLeft || b.Left >= screenRight) continue;
                    var type = c.Cached.ControlType;
                    if (!Solid.Contains(type))
                    {
                        queue.Enqueue(c.GetUpdatedCache(cache));
                        continue;
                    }
                    int l = (int)b.Left, r = (int)Math.Ceiling(b.Right);
                    if (type == ControlType.Edit)
                    {
                        if (c.Cached.HasKeyboardFocus) { typing.Add((l, r)); busy.Add((l, r)); continue; }
                        // Only the text is in the way; clicking the rest of the field does the same thing.
                        // Measured a bit large (15 px Segoe UI, Chrome's is 14) plus a margin: erring wide is safe.
                        string text = c.GetCachedPropertyValue(ValuePattern.ValueProperty) as string ?? "";
                        int end = l + (int)Math.Ceiling(TextWidth(text, 15 * scale) + 20 * scale);
                        busy.Add((l, Math.Min(r, end)));
                        continue;
                    }
                    busy.Add((l, r));
                }
            }

            int pad = (int)(6 * scale);
            int lo = Math.Max(screenLeft, win.Left) + pad, hi = Math.Min(screenRight, win.Right) - pad;
            int? best = null;
            int x0 = lo;
            foreach (var (l, r) in busy.Where(i => i.r > lo && i.l < hi).OrderBy(i => i.l).Append((hi + pad, hi + pad)))
            {
                int x1 = l - pad;
                if (x1 - x0 >= need)
                {
                    int x = Math.Clamp(prefer, x0 + need / 2, x1 - need / 2);
                    if (best == null || Math.Abs(x - prefer) < Math.Abs(best.Value - prefer)) best = x;
                }
                x0 = Math.Max(x0, r + pad);
            }

            bool coversTyping = best == null && typing.Any(t => t.l < prefer + need / 2 && t.r > prefer - need / 2);
            return new Result(best, coversTyping);
        }
        catch (ElementNotAvailableException) { return null; } // the window closed or changed while being read
        catch (Exception ex) { App.Log(ex); return null; }
    }

    private static readonly Typeface face = new("Segoe UI");

    private static double TextWidth(string text, double size) =>
        text.Length == 0 ? 0 : new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, Brushes.Black, 1.0).WidthIncludingTrailingWhitespace;
}
