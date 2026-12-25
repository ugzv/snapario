namespace Snapario.Core;

/// <summary>Measured on the covered picture, in premultiplied RGBA.</summary>
public readonly record struct AdaptivePalette
{
    public double Hue { get; }
    public double Secondary { get; }
    public double Intensity { get; }
    public Point Center { get; }
    /// <summary>
    /// How much goes on in the picture, from 0 for a plain page to 1 for a photo or a mix of
    /// strong colours.
    /// </summary>
    public double Busyness { get; }
    /// <summary>From 0 for black to 1 for white, as at the picture's edges.</summary>
    public double Brightness { get; }
    /// <summary>
    /// How strong the main colour is where it shows, from 0 for a tint of cream to 1 for a pure
    /// one. Leather and brick are in between, and call for softer colours than a blue button.
    /// </summary>
    public double Vividness { get; }
    /// <summary>
    /// A third colour, clearly apart from the main one: a yellow sun on a blue card, a red pin on
    /// a map, or the site's own colour. Null when nothing stands out.
    /// </summary>
    public double? Accent { get; }

    /// <summary>The hues as the eye spaces them, for mixing in a <see cref="Backdrop"/>.</summary>
    internal double TintHue => TintHueOf(Hue);
    internal double SecondTintHue => TintHueOf(Secondary);
    internal double? AccentTintHue => Accent is double hue ? TintHueOf(hue) : null;

    static double TintHueOf(double hue)
    {
        double Channel(double offset) =>
            Math.Min(1, Math.Max(0, Math.Abs((hue * 6 + offset) % 6 - 3) - 1));
        return Tint.FromRgb(Channel(0), Channel(4), Channel(2)).Hue;
    }

    public AdaptivePalette(byte[] rgba, int side, byte[]? icon = null)
    {
        var picture = new Sample(rgba, side);
        // The site's colour, when its icon has one. A black or white logo has none.
        var site = icon is null || icon.Length == 0 ? null : new Sample(icon, side);
        var brand = site is { Energy: > 0.02 } ? site.Hue : null;
        // A page with hardly any colour of its own, such as a document, a form or a terminal,
        // takes the site's colour. Without one, neutral pages range from warm paper to cool
        // graphite as the ink coverage grows.
        var plain = picture.Hue is null || picture.Energy < 0.006;
        var hue = (plain ? brand : null) ?? picture.Hue ?? (picture.Brightness > 0.88 ? 0.095 : 0.45);
        Hue = hue;
        var led = plain && brand is not null;
        Intensity = led ? 0.5 : Math.Min(1, Math.Sqrt(picture.Energy) * 2);
        Center = picture.Center;
        Brightness = picture.Brightness;
        Vividness = led ? Math.Max(picture.Vividness, site?.Vividness ?? 0) : picture.Vividness;
        Busyness = Math.Min(1, Math.Max(0, picture.Detail * 30 + picture.Energy * (picture.Hues - 1) * 3 - 0.6));

        // On mostly neutral screens a smaller accent can be far from the main
        // hue. Keep both, so the colours run from one to the other.
        var sparse = picture.Energy < 0.01;
        var (low, high) = sparse ? (0.1, 0.5) : (0.05, 0.21);
        var neighbors = new List<int>();
        for (var i = 0; i < picture.Votes.Length; i++)
        {
            var distance = Math.Abs(Delta((double)i / BinCount - hue));
            if (distance >= low && distance <= high) neighbors.Add(i);
        }
        var neighborAt = SwiftSupport.FirstMax(neighbors, (a, b) => picture.Votes[a] < picture.Votes[b]);
        var drift = hue < 0.32 || hue > 0.8 ? -0.07 : 0.07;
        if (!led && picture.Hue != null && neighborAt is int found && picture.Votes[neighbors[found]] > picture.Total * (sparse ? 0.03 : 0.08))
        {
            drift = Delta((double)neighbors[found] / BinCount - hue);
        }
        // A site's colour that is close to the picture's leans the second hue its way.
        var shift = brand is double b ? Delta(b - hue - drift) * 0.25 : 0;
        Secondary = (hue + drift + shift + 1) % 1;

        // The accent is the picture's own when it has one, else the site's, as long as it is
        // clearly apart from the main hue. On a site-led page, the page's own colour is it.
        double? Apart(double? other) => other is double o && Math.Abs(Delta(o - hue)) >= 0.1 ? o : null;
        Accent = led ? Apart(picture.Hue) ?? Apart(picture.Accent) : Apart(picture.Accent) ?? Apart(brand);
    }

    const int BinCount = 36;

    static double Delta(double h) => h - h.Rounded();

    sealed class Sample
    {
        public double[] Votes = new double[BinCount];
        public double? Hue;
        public double Total;
        public double Energy;
        public Point Center = new(0.5, 0.5);
        public double Brightness = 1;
        /// <summary>How much neighbouring pixels differ, on average.</summary>
        public double Detail;
        /// <summary>How many hues share the colour in the picture.</summary>
        public double Hues = 1;
        /// <summary>How strong the main hue is in the pixels that have it.</summary>
        public double Vividness;
        /// <summary>The strongest other colour, when it takes up enough to count.</summary>
        public double? Accent;

        public Sample(byte[] rgba, int side)
        {
            if (!(side > 0)) return;
            double light = 0, weight = 0, area = 0;
            var above = new double?[side];
            double? before = null;
            double steps = 0, pairs = 0;
            double momentX = 0, momentY = 0;
            var strengths = new double[BinCount];
            var band = Math.Max(1, side / 8);
            for (var i = 0; i < rgba.Length / 4; i++)
            {
                var alpha = rgba[4 * i + 3] / 255.0;
                if (i % side == 0) before = null;
                if (!(alpha > 0.1)) { before = null; above[i % side] = null; continue; }
                var r = rgba[4 * i] / 255.0;
                var g = rgba[4 * i + 1] / 255.0;
                var b = rgba[4 * i + 2] / 255.0;
                int x = i % side, y = i / side;
                int dx = Math.Min(x, side - 1 - x), dy = Math.Min(y, side - 1 - y);
                double edge = Math.Min(dx, dy) < band ? 3 : 1;
                var tone = 0.2126 * r + 0.7152 * g + 0.0722 * b;
                // One hard edge, as round a card, counts no more than a soft one.
                foreach (var neighbor in new[] { before, above[x] })
                {
                    if (neighbor is double old) { steps += Math.Min(0.25, Math.Abs(tone - old)); pairs += 1; }
                }
                before = tone;
                above[x] = tone;
                light += tone * edge;
                weight += alpha * edge;
                // The corners of a rounded card can still contain the surrounding page.
                if (Math.Max(dx, dy) < side / 16) continue;
                area += alpha;

                var peak = Math.Max(r, Math.Max(g, b));
                var chroma = peak - Math.Min(r, Math.Min(g, b));
                if (!(chroma > 0.08 * alpha)) continue;
                double sector;
                if (peak == r) sector = (g - b) / chroma;
                else if (peak == g) sector = 2 + (b - r) / chroma;
                else sector = 4 + (r - g) / chroma;
                var bin = (int)((sector + 6) * Votes.Length / 6).Rounded() % Votes.Length;
                var vote = chroma * chroma / alpha;
                Votes[bin] += vote;
                strengths[bin] += vote * chroma / alpha;
                momentX += vote * (x + 0.5);
                momentY += vote * (y + 0.5);
            }
            if (weight > 0) Brightness = light / weight;
            if (pairs > 0) Detail = steps / pairs;
            Total = Votes.Sum();
            if (!(Total > 0)) return;
            Energy = Total / area;
            Hues = Math.Exp(Votes.Aggregate(0.0, (sum, v) => v > 0 ? sum - v / Total * Math.Log(v / Total) : sum));
            Center = new Point(momentX / Total / side, momentY / Total / side);
            var strongest = SwiftSupport.FirstMax(Votes, (a, b) => a < b) ?? 0;
            var n = Votes.Length;
            int[] Near(int bin) => [(bin + n - 1) % n, bin, (bin + 1) % n];
            var near = Near(strongest);
            Vividness = near.Sum(i => strengths[i]) / near.Sum(i => Votes[i]);
            // Even a light cream panel can carry a consistent tint.
            if (Energy > 0.001) Hue = (double)strongest / n;
            // Neighbouring bins are one colour, so peaks are found on their sums. An accent
            // must be some way round the wheel and more than a speck.
            var summed = Enumerable.Range(0, n).Select(i => Near(i).Sum(j => Votes[j])).ToArray();
            var peaks = Enumerable.Range(0, n).Where(i =>
            {
                var away = Math.Abs(i - strongest);
                return Math.Min(away, n - away) >= 4 && summed[i] >= summed[(i + 1) % n] && summed[i] >= summed[(i + n - 1) % n];
            }).ToList();
            if (SwiftSupport.FirstMax(peaks, (a, b) => summed[a] < summed[b]) is not int peakAt) return;
            var other = peaks[peakAt];
            if (!(summed[other] > 0)) return;
            // A pure colour counts in smaller amounts, as a yellow sun does on a blue card.
            near = Near(other);
            var purity = near.Sum(i => strengths[i]) / summed[other];
            // Bins are ten degrees wide. Weigh the three, or a golden sun reads as lime.
            var lean = (Votes[near[2]] - Votes[near[0]]) / summed[other];
            if (summed[other] > Total * (purity > 0.4 ? 0.004 : 0.012)) Accent = ((other + lean) / n + 1) % 1;
        }
    }
}
