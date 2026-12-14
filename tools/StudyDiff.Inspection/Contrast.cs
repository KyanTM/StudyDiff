using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.VisualTree;

internal sealed class Contrast
{
    readonly List<(string Theme, string Screen, int Count, double Lowest)> results = [];

    private readonly record struct Rgb(double R, double G, double B)
    {
        public Rgb Blend(Rgb top, double alpha) =>
            new(R + (top.R - R) * alpha, G + (top.G - G) * alpha, B + (top.B - B) * alpha);

        static double Linear(double c) =>
            c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4);

        public double Luminance => .2126 * Linear(R) + .7152 * Linear(G) + .0722 * Linear(B);

        public static Rgb From(Color c) => new(c.R / 255d, c.G / 255d, c.B / 255d);
    }

    static IBrush? Background(Visual v) =>
        v switch
        {
            Border b => b.Background,
            Panel p => p.Background,
            ContentPresenter c => c.Background,
            TemplatedControl c => c.Background,
            TextBlock b => b.Background,
            _ => null,
        };

    public void Read(Window window, string screen)
    {
        var ratios = new List<double>();
        foreach (
            var label in window
                .GetVisualDescendants()
                .OfType<TextBlock>()
                .Where(b =>
                    b.IsEffectivelyVisible
                    && b.Bounds.Width > 0
                    && b.Bounds.Height > 0
                    && !string.IsNullOrWhiteSpace(b.Text)
                )
        )
        {
            if (label.Foreground is not ISolidColorBrush fg)
                continue;
            var chain = label.GetVisualAncestors().Reverse().Append(label);
            var background = new Rgb(1, 1, 1);
            var opacity = 1d;
            foreach (var visual in chain)
            {
                opacity *= visual.Opacity;
                if (Background(visual) is ISolidColorBrush fill)
                    background = background.Blend(
                        Rgb.From(fill.Color),
                        opacity * fill.Opacity * fill.Color.A / 255d
                    );
            }
            if (opacity < .01)
                continue;
            var foreground = background.Blend(
                Rgb.From(fg.Color),
                opacity * fg.Opacity * fg.Color.A / 255d
            );
            double a = background.Luminance,
                b = foreground.Luminance;
            double ratio = (Math.Max(a, b) + .05) / (Math.Min(a, b) + .05);
            if (ratio < 4.5)
                throw new InvalidOperationException(
                    $"{window.ActualThemeVariant} {screen}: {label.Name} '{label.Text}' contrast {ratio:F2}:1"
                );
            ratios.Add(ratio);
        }
        if (ratios.Count == 0)
            throw new InvalidOperationException("No visible labels in " + screen);
        results.Add((window.ActualThemeVariant.ToString()!, screen, ratios.Count, ratios.Min()));
    }

    public void Write(string root)
    {
        var lines = new List<string>
        {
            "# Desktop text contrast",
            "",
            "Measured from the Avalonia visual tree using the effective foreground, ancestor backgrounds and opacity of visible text blocks. Measurements cover the seeded fictional workspace at the two sizes used for visual inspection. Each screen fails verification below 4.5:1. This checks text contrast within those views. A full accessibility audit also requires keyboard, assistive-technology and additional interaction-state testing. [WCAG contrast criterion](https://www.w3.org/WAI/WCAG22/Understanding/contrast-minimum.html)",
            "",
            "| Theme | View | Text blocks checked | Lowest ratio |",
            "|---|---|---:|---:|",
        };
        lines.AddRange(
            results.Select(r =>
                FormattableString.Invariant(
                    $"| {r.Theme} | {r.Screen} | {r.Count} | {r.Lowest:F2}:1 |"
                )
            )
        );
        File.WriteAllLines(Path.Combine(root, "docs", "contrast.md"), lines);
    }
}
