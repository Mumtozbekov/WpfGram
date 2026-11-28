using System;
using System.Collections.Generic;
using System.Linq;

// Pure text-splitting logic, no WPF or TDLib types: WpfGram.Tests links this file.
namespace WpfGram.Rendering;

/// <summary>A tagged range of a string, in UTF-16 code units (the unit TDLib uses for entity offsets).</summary>
public readonly record struct TextSpan<T>(int Offset, int Length, T Tag);

/// <summary>
/// A piece of the text where the same set of spans applies. <see cref="Tags"/> is ordered
/// outermost first (earlier start, then longer span), so nested formatting can be applied in order.
/// </summary>
public sealed record TextSegment<T>(int Start, int Length, string Text, IReadOnlyList<T> Tags);

public static class TextSegmenter
{
    /// <summary>
    /// Splits <paramref name="text"/> at every span boundary. The segments cover the whole text in order;
    /// parts without spans get an empty tag list. Empty spans are ignored, spans are clamped to the text,
    /// and a boundary that would split a surrogate pair (emoji) is moved so the pair stays whole.
    /// </summary>
    public static List<TextSegment<T>> Split<T>(string text, IEnumerable<TextSpan<T>> spans)
    {
        var segments = new List<TextSegment<T>>();
        if (string.IsNullOrEmpty(text))
            return segments;

        var normalized = new List<(int Start, int End, int Order, T Tag)>();
        int order = 0;
        foreach (var span in spans)
        {
            int start = Math.Clamp(span.Offset, 0, text.Length);
            int end = Math.Clamp(span.Offset + Math.Max(span.Length, 0), 0, text.Length);
            start = SnapBackward(text, start);
            end = SnapForward(text, end);
            if (end > start)
                normalized.Add((start, end, order, span.Tag));
            order++;
        }

        // Outermost first: earlier start, then longer, then original order.
        normalized.Sort((a, b) =>
            a.Start != b.Start ? a.Start.CompareTo(b.Start)
            : a.End != b.End ? b.End.CompareTo(a.End)
            : a.Order.CompareTo(b.Order));

        var boundaries = new SortedSet<int> { 0, text.Length };
        foreach (var span in normalized)
        {
            boundaries.Add(span.Start);
            boundaries.Add(span.End);
        }

        int previous = -1;
        foreach (int boundary in boundaries)
        {
            if (previous >= 0 && boundary > previous)
            {
                var tags = normalized
                    .Where(s => s.Start <= previous && s.End >= boundary)
                    .Select(s => s.Tag)
                    .ToList();
                segments.Add(new TextSegment<T>(previous, boundary - previous, text.Substring(previous, boundary - previous), tags));
            }
            previous = boundary;
        }

        return segments;
    }

    // An index between a high and a low surrogate is inside one character: move it before the pair.
    private static int SnapBackward(string text, int index) =>
        IsInsideSurrogatePair(text, index) ? index - 1 : index;

    // ... or after the pair, so an entity that ends inside an emoji still covers all of it.
    private static int SnapForward(string text, int index) =>
        IsInsideSurrogatePair(text, index) ? index + 1 : index;

    private static bool IsInsideSurrogatePair(string text, int index) =>
        index > 0 && index < text.Length && char.IsHighSurrogate(text[index - 1]) && char.IsLowSurrogate(text[index]);
}
