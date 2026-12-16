using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

using AnWaSoft.Design.Wpf.Controls;
using AnWaSoft.Design.Wpf.Status;

using CodeBlock = AnWa.NetBoxPorter.Core.Manual.CodeBlock;
using Heading = AnWa.NetBoxPorter.Core.Manual.Heading;
using InlineKind = AnWa.NetBoxPorter.Core.Manual.InlineKind;
using ListBlock = AnWa.NetBoxPorter.Core.Manual.ListBlock;
using ManualBook = AnWa.NetBoxPorter.Core.Manual.ManualBook;
using ManualHit = AnWa.NetBoxPorter.Core.Manual.ManualHit;
using ManualPage = AnWa.NetBoxPorter.Core.Manual.ManualPage;
using MdBlock = AnWa.NetBoxPorter.Core.Manual.Block;
using MdInline = AnWa.NetBoxPorter.Core.Manual.Inline;
using MdParagraph = AnWa.NetBoxPorter.Core.Manual.Paragraph;
using MdTable = AnWa.NetBoxPorter.Core.Manual.Table;
using Note = AnWa.NetBoxPorter.Core.Manual.Note;
using WpfBlock = System.Windows.Documents.Block;
using WpfInline = System.Windows.Documents.Inline;
using WpfTable = System.Windows.Documents.Table;

namespace AnWa.NetBoxPorter.Gui.Windows;

/// <summary>
/// The manual: the Markdown pages embedded in the executable (<c>Manual/*.md</c>), shown as a flow document. Links
/// between pages open the page; web links open in the default browser. Colours follow the theme through resource
/// references, so the page follows a theme switch while it is open.
/// </summary>
public partial class ManualWindow : ChromeWindow
{
    private const string ResourcePrefix = "Manual/";

    private readonly ManualBook _book;
    private readonly Stack<ManualPage> _history = new();
    private ManualPage? _current;
    private bool _navigating;

    public ManualWindow()
    {
        InitializeComponent();
        _book = new ManualBook(LoadPages());
        PageList.ItemsSource = _book.Pages;
        InputBindings.Add(new KeyBinding(new ActionCommand(() => SearchBox.Focus()), Key.F, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new ActionCommand(GoBack), Key.Left, ModifierKeys.Alt));
        if (_book.Pages.Count > 0)
        {
            Open(_book.Pages[0], remember: false);
        }
    }

    private static List<(string Name, string Text)> LoadPages()
    {
        Assembly assembly = typeof(ManualWindow).Assembly;
        var pages = new List<(string, string)>();
        foreach (string resource in assembly.GetManifestResourceNames().Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal)))
        {
            using Stream stream = assembly.GetManifestResourceStream(resource)!;
            using var reader = new StreamReader(stream);
            pages.Add((resource[ResourcePrefix.Length..], reader.ReadToEnd()));
        }

        return pages;
    }

    private void Open(ManualPage page, bool remember)
    {
        if (remember && _current is not null && _current != page)
        {
            _history.Push(_current);
        }

        _current = page;
        BackButton.IsEnabled = _history.Count > 0;
        PageView.Document = Render(page);
        _navigating = true;
        PageList.SelectedItem = page;
        _navigating = false;
    }

    private void GoBack()
    {
        if (_history.TryPop(out ManualPage? page))
        {
            Open(page, remember: false);
        }
    }

    private void OnBackClick(object sender, RoutedEventArgs e) => GoBack();

    private void OnPageSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!_navigating && PageList.SelectedItem is ManualPage page && page != _current)
        {
            Open(page, remember: true);
        }
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        string query = SearchBox.Text.Trim();
        bool searching = query.Length >= 2;
        IReadOnlyList<ManualHit> hits = searching ? _book.Search(query) : [];
        HitList.ItemsSource = hits;
        HitList.Visibility = searching && hits.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        NoHitsText.Visibility = searching && hits.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        PageList.Visibility = searching ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnHitSelected(object sender, SelectionChangedEventArgs e)
    {
        if (HitList.SelectedItem is ManualHit hit)
        {
            Open(hit.Page, remember: true);
        }
    }

    private void OnLinkClick(string target)
    {
        if (_book.Find(target) is { } page)
        {
            Open(page, remember: true);
            return;
        }

        if (Uri.TryCreate(target, UriKind.Absolute, out Uri? uri) && uri.Scheme is "https" or "http")
        {
            try
            {
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                MessageDialog.Show(this, $"Der Link konnte nicht geöffnet werden: {ex.Message}", "Handbuch", StatusKind.Warning);
            }
        }
    }

    private FlowDocument Render(ManualPage page)
    {
        var document = new FlowDocument
        {
            PagePadding = new Thickness(32, 24, 32, 32),
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 14,
            LineHeight = 22,
            TextAlignment = TextAlignment.Left,
        };
        document.SetResourceReference(FlowDocument.ForegroundProperty, "MaterialDesign.Brush.Foreground");
        document.SetResourceReference(FlowDocument.BackgroundProperty, "MaterialDesign.Brush.Card.Background");
        foreach (MdBlock block in page.Blocks)
        {
            document.Blocks.Add(Render(block));
        }

        return document;
    }

    private WpfBlock Render(MdBlock block)
    {
        switch (block)
        {
            case Heading heading:
                var title = new Paragraph
                {
                    FontSize = heading.Level switch { 1 => 26, 2 => 19, _ => 16 },
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, heading.Level == 1 ? 0 : 18, 0, 8),
                };
                AddInlines(title.Inlines, heading.Text);
                return title;

            case ListBlock list:
                var items = new List { MarkerStyle = list.Ordered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc, Margin = new Thickness(0, 0, 0, 12) };
                foreach (IReadOnlyList<MdInline> item in list.Items)
                {
                    var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 4) };
                    AddInlines(paragraph.Inlines, item);
                    items.ListItems.Add(new ListItem(paragraph));
                }

                return items;

            case CodeBlock code:
                var pre = new Paragraph(new Run(code.Text))
                {
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 13,
                    LineHeight = 19,
                    Padding = new Thickness(12, 8, 12, 8),
                    Margin = new Thickness(0, 0, 0, 12),
                };
                pre.SetResourceReference(TextElement.BackgroundProperty, "AnWaSoft.Brush.PanelBackground");
                return pre;

            case MdTable table:
                return RenderTable(table);

            case Note note:
                var quote = new Paragraph { Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 0, 12), BorderThickness = new Thickness(3, 0, 0, 0) };
                quote.SetResourceReference(TextElement.BackgroundProperty, "AnWaSoft.Brush.PanelBackground");
                quote.SetResourceReference(WpfBlock.BorderBrushProperty, "AnWaSoft.Brush.Accent");
                AddInlines(quote.Inlines, note.Text);
                return quote;

            case MdParagraph text:
                var body = new Paragraph { Margin = new Thickness(0, 0, 0, 12) };
                AddInlines(body.Inlines, text.Text);
                return body;

            default:
                return new Paragraph();
        }
    }

    private WpfTable RenderTable(MdTable table)
    {
        var result = new WpfTable { CellSpacing = 0, Margin = new Thickness(0, 0, 0, 12) };
        int columns = table.Header.Count;
        for (int i = 0; i < columns; i++)
        {
            result.Columns.Add(new TableColumn { Width = i == columns - 1 ? new GridLength(2, GridUnitType.Star) : new GridLength(1, GridUnitType.Star) });
        }

        var group = new TableRowGroup();
        group.Rows.Add(Row(table.Header, header: true));
        foreach (IReadOnlyList<IReadOnlyList<MdInline>> row in table.Rows)
        {
            group.Rows.Add(Row(row, header: false));
        }

        result.RowGroups.Add(group);
        return result;

        TableRow Row(IReadOnlyList<IReadOnlyList<MdInline>> cells, bool header)
        {
            var row = new TableRow();
            for (int i = 0; i < columns; i++)
            {
                var paragraph = new Paragraph { Margin = new Thickness(0) };
                if (header)
                {
                    paragraph.FontWeight = FontWeights.SemiBold;
                }

                if (i < cells.Count)
                {
                    AddInlines(paragraph.Inlines, cells[i]);
                }

                var cell = new TableCell(paragraph) { Padding = new Thickness(8, 5, 8, 5), BorderThickness = new Thickness(0, 0, 0, 1) };
                cell.SetResourceReference(TableCell.BorderBrushProperty, "MaterialDesign.Brush.Separator");
                row.Cells.Add(cell);
            }

            return row;
        }
    }

    private void AddInlines(InlineCollection target, IEnumerable<MdInline> inlines)
    {
        foreach (MdInline inline in inlines)
        {
            WpfInline element;
            switch (inline.Kind)
            {
                case InlineKind.Bold:
                    element = new Bold(new Run(inline.Text));
                    break;
                case InlineKind.Code:
                    var code = new Run(inline.Text) { FontFamily = new FontFamily("Consolas"), FontSize = 13 };
                    code.SetResourceReference(TextElement.BackgroundProperty, "AnWaSoft.Brush.PanelBackground");
                    element = code;
                    break;
                case InlineKind.Link:
                    var link = new Hyperlink(new Run(inline.Text)) { Cursor = Cursors.Hand, ToolTip = inline.Target };
                    link.SetResourceReference(TextElement.ForegroundProperty, "MaterialDesign.Brush.Primary");
                    string target1 = inline.Target ?? string.Empty;
                    link.Click += (_, _) => OnLinkClick(target1);
                    element = link;
                    break;
                default:
                    element = new Run(inline.Text);
                    break;
            }

            target.Add(element);
        }
    }
}
