using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

using AnWa.NetBoxPorter.Core.Help;

namespace AnWa.NetBoxPorter.Gui.Help;

/// <summary>Turns a topic of the manual into a document in the colours of the application.</summary>
internal static class HelpPage
{
    /// <param name="words">Words of the search, which are marked.</param>
    /// <param name="open">Opens the target of a link.</param>
    public static FlowDocument Create(HelpTopic topic, IReadOnlyCollection<string> words, Action<string> open)
    {
        var document = new FlowDocument { PagePadding = new Thickness(8, 4, 16, 8), TextAlignment = TextAlignment.Left, FontSize = 14 };
        document.SetResourceReference(FlowDocument.FontFamilyProperty, "AnWaSoft.FontFamily");
        document.SetResourceReference(FlowDocument.ForegroundProperty, "MaterialDesign.Brush.Foreground");
        document.Blocks.Add(Text(topic.Title, new Thickness(0, 0, 0, 12), p => (p.FontSize, p.FontWeight) = (22, FontWeights.SemiBold)));
        foreach (HelpBlock block in topic.Blocks)
        {
            document.Blocks.Add(block.Kind switch
            {
                HelpBlockKind.Item => Item(block),
                HelpBlockKind.Quote => Quote(block),
                HelpBlockKind.Code => Code(block),
                HelpBlockKind.Table => Table(block.Rows!),
                HelpBlockKind.Picture => Picture(block),
                _ => Text(block.Text, new Thickness(0, 0, 0, 12)),
            });
        }

        return document;

        Paragraph Text(string text, Thickness margin, Action<Paragraph>? change = null)
        {
            var paragraph = new Paragraph { Margin = margin };
            paragraph.Inlines.AddRange(HelpBook.Inlines(text).Select(Inline));
            change?.Invoke(paragraph);
            return paragraph;
        }

        Inline Inline(HelpInline inline)
        {
            var span = inline.Style == HelpStyle.Link ? new Hyperlink { ToolTip = inline.Target.StartsWith('#') ? null : inline.Target } : new Span();
            foreach ((string part, bool isHit) in HelpBook.Mark(inline.Text, words))
            {
                var run = new Run(part);
                if (isHit)
                {
                    run.SetResourceReference(TextElement.BackgroundProperty, "AnWaSoft.Brush.Status.WarningTint");
                }

                span.Inlines.Add(run);
            }

            switch (inline.Style)
            {
                case HelpStyle.Bold:
                    span.FontWeight = FontWeights.SemiBold;
                    break;
                case HelpStyle.Code:
                    span.SetResourceReference(TextElement.FontFamilyProperty, "AnWaSoft.FontFamily.Mono");
                    break;
                case HelpStyle.Link:
                    span.SetResourceReference(TextElement.ForegroundProperty, "AnWaSoft.Brush.Primary");
                    ((Hyperlink)span).Click += (_, _) => open(inline.Target);
                    break;
            }

            return span;
        }

        // The number stays the one of the text, also when a picture stands between two steps.
        Paragraph Item(HelpBlock block) => Text(block.Text, new Thickness(24 + (24 * block.Level), 0, 0, 6), p =>
        {
            p.TextIndent = -24;
            p.Inlines.InsertBefore(p.Inlines.FirstInline, new InlineUIContainer(new TextBlock { Text = block.Marker, Width = 24 }) { BaselineAlignment = BaselineAlignment.TextBottom });
        });

        Paragraph Quote(HelpBlock block) => Text(block.Text, new Thickness(0, 4, 0, 16), p =>
        {
            p.Padding = new Thickness(12, 8, 12, 8);
            p.BorderThickness = new Thickness(4, 0, 0, 0);
            p.SetResourceReference(Block.BorderBrushProperty, "AnWaSoft.Brush.Accent");
            p.SetResourceReference(TextElement.BackgroundProperty, "AnWaSoft.Brush.PanelBackground");
        });

        static Paragraph Code(HelpBlock block)
        {
            var paragraph = new Paragraph(new Run(block.Text)) { Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(12, 8, 12, 8), FontSize = 13 };
            paragraph.SetResourceReference(TextElement.FontFamilyProperty, "AnWaSoft.FontFamily.Mono");
            paragraph.SetResourceReference(TextElement.BackgroundProperty, "AnWaSoft.Brush.PanelBackground");
            return paragraph;
        }

        Table Table(IReadOnlyList<IReadOnlyList<string>> rows)
        {
            var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 0, 0, 16) };
            var group = new TableRowGroup();
            table.RowGroups.Add(group);
            foreach (IReadOnlyList<string> cells in rows)
            {
                var row = new TableRow();
                foreach (string text in cells)
                {
                    var cell = new TableCell(Text(text, default)) { Padding = new Thickness(0, 6, 12, 6), BorderThickness = new Thickness(0, 0, 0, 1) };
                    cell.SetResourceReference(TableCell.BorderBrushProperty, "AnWaSoft.Brush.Status.NeutralTint");
                    row.Cells.Add(cell);
                }

                if (group.Rows.Count == 0)
                {
                    row.FontWeight = FontWeights.SemiBold;
                }

                group.Rows.Add(row);
            }

            return table;
        }

        static BlockUIContainer Picture(HelpBlock block)
        {
            using Stream stream = HelpBook.OpenFile(block.Text)!;
            var source = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);

            // One pixel of the picture is one unit, whatever resolution the file names.
            var image = new Image { Source = source, MaxWidth = source.PixelWidth, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            AutomationProperties.SetName(image, block.Marker);
            return new BlockUIContainer(image) { Margin = new Thickness(0, 4, 0, 16) };
        }
    }
}
