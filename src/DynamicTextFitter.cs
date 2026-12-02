using System;
using System.Collections.Generic;

namespace VoK.HealersHelper;

internal readonly record struct FittedTextResult(
    string Text,
    float FontSize,
    float Scale,
    float MeasuredWidth,
    float MeasuredHeight,
    bool Truncated);

// Pure managed, jitter-free dynamic text fitter + smooth ratchet box-width controller
// shared across DH 5 (Dear ImGui 1.92) and DH 4 (WinForms/GDI+) overlays.
// - Canonicalizes ASCII digits ('0'..'9' -> '8') before computing fit/layout widths so
//   rapidly ticking HP/THP/countdown numbers produce 0.000 px width/scale jitter.
// - Quantizes scale downward in 0.025 (2.5%) steps so rendered text never overflows.
// - Shrinks immediately on overflow (zero-frame bleed) and grows back up only after a
//   +0.05 (5%) deadband so borderline strings never shimmer or oscillate.
// - Truncates cleanly with an ellipsis ("…") if text still exceeds availWidth at minScale.
internal sealed class DynamicTextFitter
{
    public const float DefaultMinScale = 0.58f;
    public const float ScaleQuantizeStep = 0.025f;
    public const float ScaleQuantizeReciprocal = 40f;
    public const float ScaleGrowDeadband = 0.05f;
    public const int MaxScaleCacheEntries = 128;
    public const int MaxWidthCacheEntries = 64;
    public const float DefaultWidthShrinkThreshold = 16f;
    public const double DefaultWidthShrinkHoldSeconds = 1.2;

    private readonly record struct WidthRatchetEntry(
        float Width,
        bool PendingShrink,
        double ShrinkStartedAt);

    private readonly Dictionary<string, float> _scaleCache = new(StringComparer.Ordinal);
    private readonly Queue<string> _scaleOrder = new();
    private readonly Dictionary<string, WidthRatchetEntry> _widthCache = new(StringComparer.Ordinal);
    private readonly Queue<string> _widthOrder = new();

    public int CachedScaleCount => _scaleCache.Count;
    public int CachedWidthCount => _widthCache.Count;

    public static string CanonicalizeDigits(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "";

        bool needsReplace = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is >= '0' and <= '9' && c != '8')
            {
                needsReplace = true;
                break;
            }
        }

        if (!needsReplace)
            return text;

        return string.Create(text.Length, text, static (dst, src) =>
        {
            for (int i = 0; i < src.Length; i++)
            {
                char c = src[i];
                dst[i] = (c is >= '0' and <= '9') ? '8' : c;
            }
        });
    }

    public float ComputeScale(
        string slotKey,
        float canonicalWidth,
        float canonicalHeight,
        float availWidth,
        float availHeight,
        float minScale = DefaultMinScale)
    {
        float safeMin = float.IsFinite(minScale) ? Math.Clamp(minScale, 0.1f, 1.0f) : DefaultMinScale;
        float safeCanonW = float.IsFinite(canonicalWidth) ? Math.Max(1f, canonicalWidth) : 1f;
        float safeCanonH = float.IsFinite(canonicalHeight) ? Math.Max(1f, canonicalHeight) : 1f;
        float safeAvailW = SanitizeAvailableDimension(availWidth);
        float safeAvailH = SanitizeAvailableDimension(availHeight);

        float rawScale = Math.Min(1.0f, Math.Min(safeAvailW / safeCanonW, safeAvailH / safeCanonH));
        float quantized = Math.Clamp(
            MathF.Floor(rawScale * ScaleQuantizeReciprocal) / ScaleQuantizeReciprocal,
            safeMin,
            1.0f);

        if (string.IsNullOrEmpty(slotKey))
            return quantized;

        if (_scaleCache.TryGetValue(slotKey, out float cached))
        {
            float next;
            if (quantized < cached)
            {
                // Shrink immediately: zero-frame overflow.
                next = quantized;
            }
            else if (quantized >= cached + ScaleGrowDeadband - 1e-5f)
            {
                // Grow back up only after clearing the 5% deadband.
                next = quantized;
            }
            else
            {
                // Hold cached scale inside the hysteresis deadband (also respect minScale clamp).
                next = Math.Clamp(cached, safeMin, 1.0f);
            }

            _scaleCache[slotKey] = next;
            return next;
        }

        StoreScaleEntry(slotKey, quantized);
        return quantized;
    }

    public FittedTextResult Fit(
        string slotKey,
        string? text,
        float baseFontSize,
        float availWidth,
        float availHeight,
        Func<string, float, (float Width, float Height)> measure,
        float minScale = DefaultMinScale)
    {
        ArgumentNullException.ThrowIfNull(measure);

        float safeBaseFont = float.IsFinite(baseFontSize) ? Math.Max(1f, baseFontSize) : 12f;
        float safeAvailW = SanitizeAvailableDimension(availWidth);
        float safeAvailH = SanitizeAvailableDimension(availHeight);
        float safeMin = float.IsFinite(minScale) ? Math.Clamp(minScale, 0.1f, 1.0f) : DefaultMinScale;

        if (string.IsNullOrEmpty(text))
            return new FittedTextResult("", safeBaseFont, 1.0f, 0f, 0f, false);

        string canonical = CanonicalizeDigits(text);
        var (canonW, canonH) = SanitizeMeasurement(measure(canonical, safeBaseFont));
        float scale = ComputeScale(slotKey, canonW, canonH, safeAvailW, safeAvailH, safeMin);
        float fittedFont = Math.Max(1f, safeBaseFont * scale);
        var (actualW, actualH) = SanitizeMeasurement(measure(text, fittedFont));

        // Guard against proportional fonts where a non-digit glyph or kerning pair slightly exceeds canonical width.
        if (actualW > safeAvailW + 0.5f && scale > safeMin)
        {
            float adjustedBaseW = actualW / Math.Max(0.1f, scale);
            float adjustedBaseH = actualH / Math.Max(0.1f, scale);
            scale = ComputeScale(slotKey, Math.Max(canonW, adjustedBaseW), Math.Max(canonH, adjustedBaseH), safeAvailW, safeAvailH, safeMin);
            fittedFont = Math.Max(1f, safeBaseFont * scale);
            (actualW, actualH) = SanitizeMeasurement(measure(text, fittedFont));
        }

        if (actualW <= safeAvailW + 0.5f)
        {
            return new FittedTextResult(text, fittedFont, scale, actualW, actualH, false);
        }

        // Still exceeds availWidth at minScale: truncate cleanly with an ellipsis ("…").
        string truncated = TruncateToFit(text, fittedFont, safeAvailW, measure, out float truncW, out float truncH);
        return new FittedTextResult(truncated, fittedFont, scale, truncW, truncH, true);
    }

    public static string TruncateToFit(
        string text,
        float fontSize,
        float availWidth,
        Func<string, float, (float Width, float Height)> measure,
        out float measuredWidth,
        out float measuredHeight)
    {
        ArgumentNullException.ThrowIfNull(measure);

        if (string.IsNullOrEmpty(text))
        {
            measuredWidth = 0f;
            measuredHeight = 0f;
            return "";
        }

        const string ellipsis = "\u2026";
        float safeAvailW = SanitizeAvailableDimension(availWidth);
        var (fullW, fullH) = SanitizeMeasurement(measure(text, fontSize));
        if (fullW <= safeAvailW + 0.5f)
        {
            measuredWidth = fullW;
            measuredHeight = fullH;
            return text;
        }

        var (ellW, ellH) = SanitizeMeasurement(measure(ellipsis, fontSize));
        if (ellW >= safeAvailW)
        {
            measuredWidth = ellW;
            measuredHeight = ellH;
            return ellipsis;
        }

        int low = 0;
        int high = text.Length - 1;
        string best = ellipsis;
        float bestW = ellW;
        float bestH = ellH;

        while (low <= high)
        {
            int mid = low + ((high - low) / 2);
            if (mid <= 0)
            {
                low = 1;
                continue;
            }

            // Avoid splitting UTF-16 surrogate pairs.
            int cut = mid;
            if (cut > 0 && cut < text.Length && char.IsHighSurrogate(text[cut - 1]) && char.IsLowSurrogate(text[cut]))
            {
                cut--;
                if (cut <= 0)
                {
                    low = mid + 1;
                    continue;
                }
            }

            string candidate = text.AsSpan(0, cut).TrimEnd().ToString() + ellipsis;
            var (cw, ch) = SanitizeMeasurement(measure(candidate, fontSize));
            if (cw <= safeAvailW + 0.25f)
            {
                best = candidate;
                bestW = cw;
                bestH = ch;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        measuredWidth = bestW;
        measuredHeight = bestH;
        return best;
    }

    public float SmoothWidth(
        string slotKey,
        float desiredWidth,
        double nowSeconds,
        float shrinkDeltaThreshold = DefaultWidthShrinkThreshold,
        double shrinkHoldSeconds = DefaultWidthShrinkHoldSeconds,
        bool forceReset = false)
    {
        float safeDesired = float.IsFinite(desiredWidth) ? Math.Max(1f, desiredWidth) : 1f;
        float safeThreshold = float.IsFinite(shrinkDeltaThreshold) ? Math.Max(0f, shrinkDeltaThreshold) : DefaultWidthShrinkThreshold;
        double safeHold = double.IsFinite(shrinkHoldSeconds) ? Math.Max(0.0, shrinkHoldSeconds) : DefaultWidthShrinkHoldSeconds;
        double safeNow = double.IsFinite(nowSeconds) ? nowSeconds : 0.0;

        if (string.IsNullOrEmpty(slotKey))
            return safeDesired;

        if (forceReset || !_widthCache.TryGetValue(slotKey, out var entry))
        {
            StoreWidthEntry(slotKey, new WidthRatchetEntry(safeDesired, false, 0.0));
            return safeDesired;
        }

        if (safeDesired >= entry.Width)
        {
            // Expand immediately so text never overflows the box.
            _widthCache[slotKey] = new WidthRatchetEntry(safeDesired, false, 0.0);
            return safeDesired;
        }

        float delta = entry.Width - safeDesired;
        if (delta < safeThreshold)
        {
            // Small drop within deadband: hold current width and cancel any pending shrink.
            if (entry.PendingShrink)
                _widthCache[slotKey] = new WidthRatchetEntry(entry.Width, false, 0.0);
            return entry.Width;
        }

        if (!entry.PendingShrink)
        {
            if (safeHold <= 0.0)
            {
                _widthCache[slotKey] = new WidthRatchetEntry(safeDesired, false, 0.0);
                return safeDesired;
            }

            _widthCache[slotKey] = new WidthRatchetEntry(entry.Width, true, safeNow);
            return entry.Width;
        }

        if (safeNow - entry.ShrinkStartedAt >= safeHold)
        {
            _widthCache[slotKey] = new WidthRatchetEntry(safeDesired, false, 0.0);
            return safeDesired;
        }

        return entry.Width;
    }

    public void ResetWidth(string slotKey)
    {
        if (!string.IsNullOrEmpty(slotKey))
            _widthCache.Remove(slotKey);
    }

    public void ResetScale(string slotKey)
    {
        if (!string.IsNullOrEmpty(slotKey))
            _scaleCache.Remove(slotKey);
    }

    public void Clear()
    {
        _scaleCache.Clear();
        _scaleOrder.Clear();
        _widthCache.Clear();
        _widthOrder.Clear();
    }

    private void StoreScaleEntry(string slotKey, float scale)
    {
        while (_scaleCache.Count >= MaxScaleCacheEntries && _scaleOrder.Count > 0)
        {
            string oldest = _scaleOrder.Dequeue();
            _scaleCache.Remove(oldest);
        }

        if (_scaleCache.Count >= MaxScaleCacheEntries)
        {
            _scaleCache.Clear();
            _scaleOrder.Clear();
        }

        _scaleCache[slotKey] = scale;
        _scaleOrder.Enqueue(slotKey);
    }

    private void StoreWidthEntry(string slotKey, WidthRatchetEntry entry)
    {
        bool existed = _widthCache.ContainsKey(slotKey);
        if (!existed)
        {
            while (_widthCache.Count >= MaxWidthCacheEntries && _widthOrder.Count > 0)
            {
                string oldest = _widthOrder.Dequeue();
                _widthCache.Remove(oldest);
            }

            if (_widthCache.Count >= MaxWidthCacheEntries)
            {
                _widthCache.Clear();
                _widthOrder.Clear();
            }

            _widthOrder.Enqueue(slotKey);
        }

        _widthCache[slotKey] = entry;
    }

    private static float SanitizeAvailableDimension(float value)
    {
        if (float.IsPositiveInfinity(value))
            return float.MaxValue;
        return float.IsFinite(value) ? Math.Max(1f, value) : 1f;
    }

    private static (float Width, float Height) SanitizeMeasurement((float Width, float Height) size)
    {
        float w = float.IsFinite(size.Width) ? Math.Max(0f, size.Width) : 0f;
        float h = float.IsFinite(size.Height) ? Math.Max(0f, size.Height) : 0f;
        return (w, h);
    }
}
