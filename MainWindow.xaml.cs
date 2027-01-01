using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Navigation;
using Microsoft.Win32;

namespace NotepadWin11;

public class NotepadTab
{
    public RichTextBox Editor { get; }
    public string? FilePath { get; set; }
    public string Title { get; set; } = "Untitled";
    public bool IsModified { get; set; }
    public bool IsFormatted { get; set; }
    public double ZoomPercent { get; set; } = 100;
    public string LastSavedText { get; set; } = "";
    public long? LastSavedBytes { get; set; }

    public bool IsCompactFormat =>
        !string.IsNullOrEmpty(FilePath) &&
        FilePath.EndsWith(".txtz", StringComparison.OrdinalIgnoreCase);

    public NotepadTab(RichTextBox editor) => Editor = editor;
}

public partial class MainWindow : Window
{
    private readonly List<NotepadTab> _tabs = new();
    private readonly List<string> _recentFiles = new();
    private NotepadTab? _activeTab;
    private readonly Border[,] _tableCells = new Border[5, 5];

    private Popup? _lastClosedPopup;
    private DateTime _lastClosedTime = DateTime.MinValue;
    private Button? _activePopupButton;

    private Hyperlink? _mouseDownLink;
    private Point _mouseDownPoint;

    private NotepadTab? _pendingCloseTab;
    private bool _closingWindowAfterTab;
    private bool _forceCloseWindow;
    private bool _suppressTextChanged;
    private int _whatsNewAnimVersion;

    private bool _wordWrapEnabled = true;
    private bool _spellCheckEnabled = true;
    private bool _autocorrectEnabled = true;
    private bool _isAutoCorrecting;

    private string _fontFamilyName = "Consolas";
    private double _baseFontSize = 14;
    private FontWeight _baseFontWeight = FontWeights.Normal;
    private FontStyle _baseFontStyle = FontStyles.Normal;

    private static readonly Dictionary<string, string> AutoCorrectMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["teh"] = "the",
        ["adn"] = "and",
        ["recieve"] = "receive",
        ["seperate"] = "separate",
        ["definately"] = "definitely",
        ["првиет"] = "привет",
        ["ошбика"] = "ошибка",
        ["сегдоня"] = "сегодня",
        ["блоктнот"] = "блокнот"
    };

    public MainWindow()
    {
        InitializeComponent();
        InitializeFontControls();
        RegisterPopupHandlers();
        BuildTablePickerGrid();

        // Открытие файлов, переданных через командную строку ("Открыть с помощью")
        var args = Environment.GetCommandLineArgs().Skip(1).Where(File.Exists).ToList();
        if (args.Count > 0)
        {
            foreach (var file in args)
                OpenFileByPath(file);
        }

        if (_tabs.Count == 0)
            CreateNewTab();
    }

    private void InitializeFontControls()
    {
        var fontNames = Fonts.SystemFontFamilies
            .Select(f => f.Source)
            .Distinct()
            .OrderBy(n => n)
            .ToList();

        FontFamilyCombo.ItemsSource = fontNames;
        FontFamilyCombo.SelectedItem = fontNames.Contains("Consolas") ? "Consolas" : fontNames.FirstOrDefault();

        int[] sizes = { 8, 9, 10, 11, 12, 14, 16, 18, 20, 22, 24, 26, 28, 36, 48, 72 };
        FontSizeCombo.ItemsSource = sizes;
        FontSizeCombo.SelectedItem = 14;

        UpdateFontPreview();
    }

    // ==================== ПЛАВНАЯ FLUENT-АНИМАЦИЯ И TOGGLE МЕНЮ ====================

    private void RegisterPopupHandlers()
    {
        Popup[] popups = { FilePopup, EditPopup, ViewPopup, HeadingPopup, ListPopup, TablePopup };
        foreach (var p in popups)
        {
            p.Closed += (_, _) =>
            {
                _lastClosedPopup = p;
                _lastClosedTime = DateTime.UtcNow;
                if (_activePopupButton != null)
                {
                    _activePopupButton.ClearValue(Button.BackgroundProperty);
                    _activePopupButton = null;
                }
            };
        }
    }

    private void OpenAnimatedPopup(Popup popup, FrameworkElement content, Button triggerButton)
    {
        if (_lastClosedPopup == popup && (DateTime.UtcNow - _lastClosedTime).TotalMilliseconds < 250)
        {
            _lastClosedPopup = null;
            return;
        }

        if (popup.IsOpen)
        {
            popup.IsOpen = false;
            return;
        }

        CloseAllPopups();
        popup.IsOpen = true;

        _activePopupButton = triggerButton;
        triggerButton.SetResourceReference(Button.BackgroundProperty, "HoverBgBrush");

        var group = (TransformGroup)content.RenderTransform;
        var translate = (TranslateTransform)group.Children[0];
        var scale = (ScaleTransform)group.Children[1];

        content.Opacity = 0;
        translate.Y = -14;
        scale.ScaleY = 0.92;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        content.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
        translate.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(-14, 0, TimeSpan.FromMilliseconds(210)) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.92, 1.0, TimeSpan.FromMilliseconds(210)) { EasingFunction = ease });
    }

    private void CloseAllPopups()
    {
        FilePopup.IsOpen = false;
        EditPopup.IsOpen = false;
        ViewPopup.IsOpen = false;
        HeadingPopup.IsOpen = false;
        ListPopup.IsOpen = false;
        TablePopup.IsOpen = false;
    }

    private void FileBtn_Click(object sender, RoutedEventArgs e) => OpenAnimatedPopup(FilePopup, FilePopupContent, FileBtn);
    private void EditBtn_Click(object sender, RoutedEventArgs e) => OpenAnimatedPopup(EditPopup, EditPopupContent, EditBtn);
    private void ViewBtn_Click(object sender, RoutedEventArgs e) => OpenAnimatedPopup(ViewPopup, ViewPopupContent, ViewBtn);

    private void HeadingBtn_Click(object sender, RoutedEventArgs e)
    {
        UpdateHeadingPopupIndicator();
        OpenAnimatedPopup(HeadingPopup, HeadingPopupContent, HeadingBtn);
    }

    private void ListBtn_Click(object sender, RoutedEventArgs e) => OpenAnimatedPopup(ListPopup, ListPopupContent, ListBtn);
    private void TableBtn_Click(object sender, RoutedEventArgs e) => OpenAnimatedPopup(TablePopup, TablePopupContent, TableBtn);

    // ==================== ВКЛАДКИ И РЕДАКТОР ====================

    private void CreateNewTab(string title = "Untitled", string? path = null, bool isMarkdown = false)
    {
        var fontFamily = new FontFamily(_fontFamilyName);
        var doc = new FlowDocument
        {
            PagePadding = new Thickness(0),
            FontFamily = fontFamily,
            FontSize = _baseFontSize,
            FontWeight = _baseFontWeight,
            FontStyle = _baseFontStyle
        };

        var editor = new RichTextBox
        {
            BorderThickness = new Thickness(0),
            Padding = new Thickness(16, 12, 16, 12),
            FontFamily = fontFamily,
            FontSize = _baseFontSize,
            FontWeight = _baseFontWeight,
            FontStyle = _baseFontStyle,
            AcceptsTab = true,
            IsDocumentEnabled = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = _wordWrapEnabled ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto,
            Document = doc
        };

        var linkStyle = new Style(typeof(Hyperlink));
        linkStyle.Setters.Add(new Setter(FrameworkContentElement.CursorProperty, Cursors.Hand));
        linkStyle.Setters.Add(new Setter(TextElement.ForegroundProperty, new DynamicResourceExtension("AccentBrush")));
        linkStyle.Setters.Add(new EventSetter(Hyperlink.RequestNavigateEvent, new RequestNavigateEventHandler(Hyperlink_RequestNavigate)));

        var hoverTrigger = new Trigger { Property = ContentElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(TextElement.ForegroundProperty, new DynamicResourceExtension("AccentHoverBrush")));
        linkStyle.Triggers.Add(hoverTrigger);

        editor.Resources.Add(typeof(Hyperlink), linkStyle);

        editor.SetResourceReference(Control.BackgroundProperty, "EditorBgBrush");
        editor.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        SpellCheck.SetIsEnabled(editor, _spellCheckEnabled);

        var tab = new NotepadTab(editor)
        {
            Title = title,
            FilePath = path,
            IsFormatted = isMarkdown,
            LastSavedText = GetPlainText(editor)
        };

        editor.TextChanged += (_, _) => OnEditorTextChanged(tab);
        editor.SelectionChanged += (_, _) => UpdateStatusBarAndFormatting();
        editor.PreviewKeyDown += (_, args) => OnEditorPreviewKeyDown(tab, args);
        editor.PreviewMouseLeftButtonDown += Editor_PreviewMouseLeftButtonDown;
        editor.PreviewMouseLeftButtonUp += Editor_PreviewMouseLeftButtonUp;

        _tabs.Add(tab);
        SwitchToTab(tab);
    }

    private void SwitchToTab(NotepadTab tab)
    {
        _activeTab = tab;
        EditorHost.Children.Clear();
        EditorHost.Children.Add(tab.Editor);
        ApplyWordWrapToEditor(tab.Editor);
        RenderTabs();
        UpdateStatusBarAndFormatting();
        tab.Editor.Focus();
    }

    private void RenderTabs()
    {
        TabsHost.Children.Clear();
        foreach (var tab in _tabs)
        {
            bool active = tab == _activeTab;

            var border = new Border
            {
                Width = 225,
                Height = 34,
                Margin = new Thickness(2, 0, 2, active ? -1 : 0),
                Padding = new Thickness(14, 0, 8, 0),
                CornerRadius = new CornerRadius(8, 8, 0, 0),
                BorderThickness = active ? new Thickness(1, 1, 1, 0) : new Thickness(0),
                Cursor = Cursors.Hand
            };

            if (active)
            {
                border.SetResourceReference(Border.BackgroundProperty, "ToolbarBgBrush");
                border.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");
                Panel.SetZIndex(border, 2);
            }
            else
            {
                border.Background = Brushes.Transparent;
                border.MouseEnter += (_, _) => border.SetResourceReference(Border.BackgroundProperty, "HoverBgBrush");
                border.MouseLeave += (_, _) => border.Background = Brushes.Transparent;
            }

            var grid = new Grid();
            var titleBlock = new TextBlock
            {
                Text = tab.Title,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                FontSize = 12.5,
                Margin = new Thickness(0, 0, 26, 0)
            };
            titleBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");

            var closeBtn = new Button
            {
                Width = 24,
                Height = 24,
                MinWidth = 24,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Style = (Style)FindResource("ToolbarIconButtonStyle"),
                Padding = new Thickness(0)
            };

            if (tab.IsModified)
            {
                var dot = new System.Windows.Shapes.Ellipse { Width = 6, Height = 6 };
                dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "TextSecondaryBrush");
                closeBtn.Content = dot;
            }
            else
            {
                var cross = new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M1,1 L8,8 M8,1 L1,8"),
                    StrokeThickness = 1.15,
                    Width = 9,
                    Height = 9
                };
                cross.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "TextSecondaryBrush");
                closeBtn.Content = cross;
            }

            closeBtn.Click += (_, e) => { e.Handled = true; CloseTab(tab); };

            grid.Children.Add(titleBlock);
            grid.Children.Add(closeBtn);
            border.Child = grid;
            border.MouseLeftButtonDown += (_, _) => SwitchToTab(tab);

            TabsHost.Children.Add(border);
        }
    }

    // ==================== ЗАКРЫТИЕ ВКЛАДОК И ДИАЛОГ СОХРАНЕНИЯ ====================

    private void CloseTab(NotepadTab tab)
    {
        if (tab.IsModified)
        {
            _closingWindowAfterTab = false;
            SwitchToTab(tab);
            ShowSaveChangesDialog(tab);
            return;
        }

        ForceCloseTab(tab);
    }

    private void ForceCloseTab(NotepadTab tab)
    {
        _tabs.Remove(tab);
        if (_tabs.Count == 0)
        {
            _forceCloseWindow = true;
            Close();
            return;
        }
        if (_activeTab == tab) SwitchToTab(_tabs[^1]);
        else RenderTabs();
    }

    private static string GetSavePromptFileName(NotepadTab tab)
    {
        if (!string.IsNullOrEmpty(tab.FilePath))
            return Path.GetFileName(tab.FilePath);

        string name = string.IsNullOrWhiteSpace(tab.Title) ? "Untitled" : tab.Title.Trim();
        return Path.HasExtension(name) ? name : $"{name}.txtz";
    }

    private void ShowSaveChangesDialog(NotepadTab tab)
    {
        CloseAllPopups();
        _pendingCloseTab = tab;
        SaveChangesMessageText.Text = $"Do you want to save changes to {GetSavePromptFileName(tab)}?";
        SaveChangesModalOverlay.Visibility = Visibility.Visible;

        var group = (TransformGroup)SaveChangesCard.RenderTransform;
        var translate = (TranslateTransform)group.Children[0];
        var scale = (ScaleTransform)group.Children[1];
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        SaveChangesModalOverlay.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
        translate.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.95, 1.0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.95, 1.0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
    }

    private void SavePromptSave_Click(object sender, RoutedEventArgs e)
    {
        var tab = _pendingCloseTab;
        SaveChangesModalOverlay.Visibility = Visibility.Collapsed;
        _pendingCloseTab = null;

        if (tab == null) return;

        bool saved = string.IsNullOrEmpty(tab.FilePath)
            ? SaveTabAs(tab)
            : SaveTabToFile(tab, tab.FilePath);

        if (!saved)
        {
            _closingWindowAfterTab = false;
            return;
        }

        ContinueClosingAfterPrompt(tab);
    }

    private void SavePromptDontSave_Click(object sender, RoutedEventArgs e)
    {
        var tab = _pendingCloseTab;
        SaveChangesModalOverlay.Visibility = Visibility.Collapsed;
        _pendingCloseTab = null;

        if (tab == null) return;
        tab.IsModified = false;
        ContinueClosingAfterPrompt(tab);
    }

    private void SavePromptCancel_Click(object sender, RoutedEventArgs e)
    {
        SaveChangesModalOverlay.Visibility = Visibility.Collapsed;
        _pendingCloseTab = null;
        _closingWindowAfterTab = false;
        _activeTab?.Editor.Focus();
    }

    private void ContinueClosingAfterPrompt(NotepadTab tab)
    {
        if (_closingWindowAfterTab)
        {
            _tabs.Remove(tab);
            var nextDirty = _tabs.FirstOrDefault(t => t.IsModified);
            if (nextDirty != null)
            {
                SwitchToTab(nextDirty);
                ShowSaveChangesDialog(nextDirty);
            }
            else
            {
                _forceCloseWindow = true;
                Close();
            }
        }
        else
        {
            ForceCloseTab(tab);
        }
    }

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (_forceCloseWindow) return;

        var dirtyTab = _tabs.FirstOrDefault(t => t.IsModified);
        if (dirtyTab == null) return;

        e.Cancel = true;
        _closingWindowAfterTab = true;
        SwitchToTab(dirtyTab);
        ShowSaveChangesDialog(dirtyTab);
    }

    // ==================== КЛИКИ ПО ССЫЛКАМ ====================

    private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        // Навигация полностью обрабатывается в Editor_PreviewMouseLeftButtonUp (единый путь без дублей)
        e.Handled = true;
    }

    private void Editor_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _mouseDownLink = FindHyperlink(e.OriginalSource as DependencyObject);

        if (_mouseDownLink == null && sender is RichTextBox ed)
        {
            var pointer = ed.GetPositionFromPoint(e.GetPosition(ed), false);
            _mouseDownLink = FindHyperlink(pointer?.Parent);
        }

        _mouseDownPoint = e.GetPosition(this);
    }

    private void Editor_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_mouseDownLink == null) return;

        var link = _mouseDownLink;
        _mouseDownLink = null;

        var pos = e.GetPosition(this);
        bool isClick = Math.Abs(pos.X - _mouseDownPoint.X) < 5 && Math.Abs(pos.Y - _mouseDownPoint.Y) < 5;

        if (isClick && sender is RichTextBox ed && ed.Selection.IsEmpty && link.NavigateUri != null)
            OpenExternalUri(link.NavigateUri);
    }

    private static Hyperlink? FindHyperlink(DependencyObject? source)
    {
        while (source != null)
        {
            if (source is Hyperlink link) return link;
            if (source is FrameworkContentElement fce)
                source = fce.Parent ?? LogicalTreeHelper.GetParent(fce);
            else if (source is ContentElement ce)
                source = LogicalTreeHelper.GetParent(ce);
            else
                source = VisualTreeHelper.GetParent(source);
        }
        return null;
    }

    private static void OpenExternalUri(Uri? uri)
    {
        if (uri == null) return;
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not open link:\n{ex.Message}", "Link", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ==================== SPELL CHECK, AUTOCORRECT И ENTER ПОСЛЕ ЗАГОЛОВКА ====================

    private void OnEditorPreviewKeyDown(NotepadTab tab, KeyEventArgs e)
    {
        HandleAutocorrectTrigger(tab, e);

        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            var currentParagraph = tab.Editor.CaretPosition.Paragraph;
            string currentTag = currentParagraph?.Tag?.ToString() ?? "Body";
            if (currentParagraph != null && currentTag != "Body")
            {
                bool atEndOfLine = new TextRange(tab.Editor.CaretPosition, currentParagraph.ContentEnd).Text.Length == 0;
                if (atEndOfLine)
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        var newP = tab.Editor.CaretPosition.Paragraph;
                        if (newP != null && newP != currentParagraph)
                        {
                            ApplyHeadingStyleToParagraph(newP, "Body", tab.ZoomPercent, true);
                            ApplyCaretTypingStyle(tab.Editor, "Body", tab.ZoomPercent);
                        }
                    });
                }
            }
        }
    }

    private void HandleAutocorrectTrigger(NotepadTab tab, KeyEventArgs e)
    {
        if (!_autocorrectEnabled || !_spellCheckEnabled || _isAutoCorrecting) return;
        if (e.Key != Key.Space && e.Key != Key.Enter && e.Key != Key.OemPeriod && e.Key != Key.OemComma)
            return;

        var caret = tab.Editor.CaretPosition;
        string before = caret.GetTextInRun(LogicalDirection.Backward);
        if (string.IsNullOrEmpty(before)) return;

        int i = before.Length - 1;
        while (i >= 0 && char.IsLetter(before[i])) i--;
        string word = before[(i + 1)..];
        if (word.Length < 2) return;

        string? replacement = null;
        if (AutoCorrectMap.TryGetValue(word, out var mapped))
        {
            replacement = mapped;
        }
        else
        {
            var wordStart = caret.GetPositionAtOffset(-word.Length);
            var spellingError = wordStart != null ? tab.Editor.GetSpellingError(wordStart) : null;
            replacement = spellingError?.Suggestions.FirstOrDefault();
        }

        if (string.IsNullOrEmpty(replacement) || string.Equals(replacement, word, StringComparison.Ordinal))
            return;

        if (char.IsUpper(word[0]) && char.IsLower(replacement[0]))
            replacement = char.ToUpper(replacement[0]) + replacement[1..];

        var start = caret.GetPositionAtOffset(-word.Length);
        if (start == null) return;

        _isAutoCorrecting = true;
        try
        {
            new TextRange(start, caret).Text = replacement;
        }
        finally
        {
            _isAutoCorrecting = false;
        }
    }

    private void OnEditorTextChanged(NotepadTab tab)
    {
        if (_isAutoCorrecting || _suppressTextChanged) return;

        string currentText = GetPlainText(tab.Editor);
        tab.IsModified = tab.IsFormatted || !string.Equals(currentText, tab.LastSavedText, StringComparison.Ordinal);

        if (tab.FilePath == null)
        {
            string plain = currentText.Trim();
            string firstLine = plain.Split('\n').FirstOrDefault()?.Trim() ?? "";
            tab.Title = string.IsNullOrEmpty(firstLine)
                ? "Untitled"
                : firstLine[..Math.Min(18, firstLine.Length)];
        }

        if (tab == _activeTab)
        {
            RenderTabs();
            UpdateStatusBarAndFormatting();
        }
    }

    private void UpdateStatusBarAndFormatting()
    {
        if (_activeTab == null) return;
        var ed = _activeTab.Editor;
        string full = GetPlainText(ed);
        int chars = full.Replace("\r", "").Replace("\n", "").Length;

        var startToCaret = new TextRange(ed.Document.ContentStart, ed.CaretPosition).Text;
        var lines = startToCaret.Split('\n');
        int ln = Math.Max(1, lines.Length);
        int col = lines.Length > 0 ? lines[^1].Replace("\r", "").Length + 1 : 1;

        LnColText.Text = $"Ln {ln}, Col {col}";
        CharCountText.Text = $"{chars} characters";
        FormatModeText.Text = _activeTab.IsFormatted ? "AA  Formatted" : "Plain text";
        ZoomText.Text = $"{_activeTab.ZoomPercent:0}%";

        // Индикатор формата файла / сжатия TXTZ
        if (_activeTab.IsCompactFormat)
        {
            EncodingText.Text = "TXTZ (CMHS)";
            if (_activeTab.IsModified)
            {
                EncodingText.ToolTip = "Compact .txtz (unsaved changes — press Ctrl+S to update stats)";
            }
            else if (_activeTab.LastSavedBytes is long savedBytes && full.Length > 0)
            {
                int utf8Bytes = Encoding.UTF8.GetByteCount(full);
                double ratio = utf8Bytes > 0 ? (savedBytes * 100.0 / utf8Bytes) : 100.0;
                double bpc = (savedBytes * 8.0) / Math.Max(1, full.Length);
                EncodingText.ToolTip = $"Compact .txtz (adaptive arithmetic coding)\n" +
                                       $"File: {savedBytes:N0} B vs UTF-8: {utf8Bytes:N0} B ({ratio:0.0}%, {bpc:0.00} bit/char)";
            }
            else
            {
                EncodingText.ToolTip = "Compact .txtz (adaptive arithmetic coding)";
            }
        }
        else if (!string.IsNullOrEmpty(_activeTab.FilePath) &&
                 _activeTab.FilePath.EndsWith(".rtf", StringComparison.OrdinalIgnoreCase))
        {
            EncodingText.Text = "RTF";
            EncodingText.ToolTip = "Rich Text Format";
        }
        else
        {
            EncodingText.Text = "UTF-8";
            EncodingText.ToolTip = "UTF-8 (save as .txtz for compact arithmetic compression)";
        }

        var accent = (Brush)Application.Current.Resources["AccentBrush"];
        var normal = (Brush)Application.Current.Resources["TextPrimaryBrush"];

        bool isBold = Equals(ed.Selection.GetPropertyValue(TextElement.FontWeightProperty), FontWeights.Bold);
        bool isItalic = Equals(ed.Selection.GetPropertyValue(TextElement.FontStyleProperty), FontStyles.Italic);
        bool isStrike = ed.Selection.GetPropertyValue(Inline.TextDecorationsProperty) is TextDecorationCollection dec
                        && dec.Any(d => d.Location == TextDecorationLocation.Strikethrough);

        BoldBtn.Foreground = isBold ? accent : normal;
        ItalicBtn.Foreground = isItalic ? accent : normal;
        StrikeBtn.Foreground = isStrike ? accent : normal;
    }

    // ==================== ШРИФТЫ И ЗАГОЛОВКИ ====================

    private (double Size, FontWeight Weight, FontStyle Style) GetStyleMetrics(string styleTag, double zoomPercent)
    {
        double scale = zoomPercent / 100.0;
        return styleTag switch
        {
            "Title" => (28 * scale, FontWeights.SemiBold, FontStyles.Normal),
            "Subtitle" => (22 * scale, FontWeights.Normal, FontStyles.Normal),
            "Heading" => (20 * scale, FontWeights.SemiBold, FontStyles.Normal),
            "Subheading" => (17 * scale, FontWeights.SemiBold, FontStyles.Normal),
            "Section" => (15.5 * scale, FontWeights.SemiBold, FontStyles.Normal),
            "Subsection" => (14.5 * scale, FontWeights.SemiBold, FontStyles.Normal),
            _ => (_baseFontSize * scale, _baseFontWeight, _baseFontStyle)
        };
    }

    private void ApplyHeadingStyleToParagraph(Paragraph p, string styleTag, double zoomPercent, bool applyWeightAndStyle)
    {
        var (size, weight, style) = GetStyleMetrics(styleTag, zoomPercent);
        var family = new FontFamily(_fontFamilyName);

        p.Tag = styleTag;
        p.FontFamily = family;
        p.FontSize = size;
        p.FontWeight = weight;
        p.FontStyle = style;

        var range = new TextRange(p.ContentStart, p.ContentEnd);
        if (!range.IsEmpty)
        {
            range.ApplyPropertyValue(TextElement.FontSizeProperty, size);
            if (applyWeightAndStyle)
            {
                range.ApplyPropertyValue(TextElement.FontWeightProperty, weight);
                range.ApplyPropertyValue(TextElement.FontStyleProperty, style);
            }
        }
    }

    private void ApplyCaretTypingStyle(RichTextBox ed, string styleTag, double zoomPercent)
    {
        var (size, weight, style) = GetStyleMetrics(styleTag, zoomPercent);
        ed.Focus();
        ed.Selection.ApplyPropertyValue(TextElement.FontFamilyProperty, new FontFamily(_fontFamilyName));
        ed.Selection.ApplyPropertyValue(TextElement.FontSizeProperty, size);
        ed.Selection.ApplyPropertyValue(TextElement.FontWeightProperty, weight);
        ed.Selection.ApplyPropertyValue(TextElement.FontStyleProperty, style);
    }

    private List<Paragraph> GetTargetParagraphs(RichTextBox ed)
    {
        var result = new List<Paragraph>();
        var startP = ed.Selection.Start.Paragraph;
        var endP = ed.Selection.End.Paragraph;

        if (startP == null)
        {
            var newP = new Paragraph();
            ed.Document.Blocks.Add(newP);
            ed.CaretPosition = newP.ContentStart;
            result.Add(newP);
            return result;
        }

        if (endP == null || startP == endP)
        {
            result.Add(startP);
            return result;
        }

        bool inside = false;
        foreach (var p in EnumerateParagraphs(ed.Document.Blocks))
        {
            if (p == startP) inside = true;
            if (inside) result.Add(p);
            if (p == endP) break;
        }

        if (result.Count == 0) result.Add(startP);
        return result;
    }

    private static IEnumerable<Paragraph> EnumerateParagraphs(BlockCollection blocks)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case Paragraph p:
                    yield return p;
                    break;
                case List list:
                    foreach (var item in list.ListItems)
                        foreach (var p in EnumerateParagraphs(item.Blocks))
                            yield return p;
                    break;
                case Table table:
                    foreach (var rg in table.RowGroups)
                        foreach (var row in rg.Rows)
                            foreach (var cell in row.Cells)
                                foreach (var p in EnumerateParagraphs(cell.Blocks))
                                    yield return p;
                    break;
            }
        }
    }

    private void UpdateHeadingPopupIndicator()
    {
        string activeTag = _activeTab?.Editor.CaretPosition.Paragraph?.Tag?.ToString() ?? "Body";
        foreach (var child in HeadingItemsPanel.Children)
        {
            if (child is not Button btn) continue;
            bool isActive = string.Equals(btn.Tag?.ToString(), activeTag, StringComparison.Ordinal);

            if (isActive)
                btn.SetResourceReference(Button.BackgroundProperty, "HoverBgBrush");
            else
                btn.ClearValue(Button.BackgroundProperty);

            if (btn.Content is StackPanel sp && sp.Children.Count > 0 && sp.Children[0] is Border pill)
                pill.Visibility = isActive ? Visibility.Visible : Visibility.Hidden;
        }
    }

    private void ApplyHeading_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopups();
        if (_activeTab == null || sender is not Button btn) return;

        string styleTag = btn.Tag?.ToString() ?? "Body";
        var ed = _activeTab.Editor;

        foreach (var p in GetTargetParagraphs(ed))
            ApplyHeadingStyleToParagraph(p, styleTag, _activeTab.ZoomPercent, true);

        ApplyCaretTypingStyle(ed, styleTag, _activeTab.ZoomPercent);

        if (styleTag != "Body") _activeTab.IsFormatted = true;
        _activeTab.IsModified = true;
        RenderTabs();
        UpdateHeadingPopupIndicator();
        UpdateStatusBarAndFormatting();
    }

    private void ApplyFontToTab(NotepadTab tab, bool applyStyleToBodyRuns)
    {
        var family = new FontFamily(_fontFamilyName);
        double scaledBase = _baseFontSize * (tab.ZoomPercent / 100.0);

        tab.Editor.FontFamily = family;
        tab.Editor.FontSize = scaledBase;
        tab.Editor.FontWeight = _baseFontWeight;
        tab.Editor.FontStyle = _baseFontStyle;

        tab.Editor.Document.FontFamily = family;
        tab.Editor.Document.FontSize = scaledBase;
        tab.Editor.Document.FontWeight = _baseFontWeight;
        tab.Editor.Document.FontStyle = _baseFontStyle;

        var fullRange = new TextRange(tab.Editor.Document.ContentStart, tab.Editor.Document.ContentEnd);
        if (!fullRange.IsEmpty)
            fullRange.ApplyPropertyValue(TextElement.FontFamilyProperty, family);

        foreach (var p in EnumerateParagraphs(tab.Editor.Document.Blocks))
        {
            string tag = p.Tag?.ToString() ?? "Body";
            ApplyHeadingStyleToParagraph(p, tag, tab.ZoomPercent, tag != "Body" || applyStyleToBodyRuns);
        }
    }

    private void UpdateFontPreview()
    {
        if (FontPreviewText == null) return;
        FontPreviewText.FontFamily = new FontFamily(_fontFamilyName);
        FontPreviewText.FontSize = _baseFontSize;
        FontPreviewText.FontWeight = _baseFontWeight;
        FontPreviewText.FontStyle = _baseFontStyle;
    }

    // ==================== ФОРМАТИРОВАНИЕ, ССЫЛКИ, ТАБЛИЦЫ ====================

    private void Bold_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTab == null) return;
        _activeTab.Editor.Focus();
        EditingCommands.ToggleBold.Execute(null, _activeTab.Editor);
        _activeTab.IsFormatted = true;
        _activeTab.IsModified = true;
        RenderTabs();
        UpdateStatusBarAndFormatting();
    }

    private void Italic_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTab == null) return;
        _activeTab.Editor.Focus();
        EditingCommands.ToggleItalic.Execute(null, _activeTab.Editor);
        _activeTab.IsFormatted = true;
        _activeTab.IsModified = true;
        RenderTabs();
        UpdateStatusBarAndFormatting();
    }

    private void Strike_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTab == null) return;
        _activeTab.Editor.Focus();
        var sel = _activeTab.Editor.Selection;
        bool hasStrike = sel.GetPropertyValue(Inline.TextDecorationsProperty) is TextDecorationCollection dec
                         && dec.Any(d => d.Location == TextDecorationLocation.Strikethrough);
        sel.ApplyPropertyValue(Inline.TextDecorationsProperty, hasStrike ? null : TextDecorations.Strikethrough);
        _activeTab.IsFormatted = true;
        _activeTab.IsModified = true;
        RenderTabs();
        UpdateStatusBarAndFormatting();
    }

    private void BulletedList_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopups();
        if (_activeTab == null) return;
        _activeTab.Editor.Focus();
        EditingCommands.ToggleBullets.Execute(null, _activeTab.Editor);
        _activeTab.IsFormatted = true;
        _activeTab.IsModified = true;
        RenderTabs();
        UpdateStatusBarAndFormatting();
    }

    private void NumberedList_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopups();
        if (_activeTab == null) return;
        _activeTab.Editor.Focus();
        EditingCommands.ToggleNumbering.Execute(null, _activeTab.Editor);
        _activeTab.IsFormatted = true;
        _activeTab.IsModified = true;
        RenderTabs();
        UpdateStatusBarAndFormatting();
    }

    private void IncreaseIndent_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopups();
        if (_activeTab == null) return;
        _activeTab.Editor.Focus();
        EditingCommands.IncreaseIndentation.Execute(null, _activeTab.Editor);
    }

    private void DecreaseIndent_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopups();
        if (_activeTab == null) return;
        _activeTab.Editor.Focus();
        EditingCommands.DecreaseIndentation.Execute(null, _activeTab.Editor);
    }

    private void ClearFormatting_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopups();
        if (_activeTab == null) return;
        var ed = _activeTab.Editor;
        bool clearAll = ed.Selection.IsEmpty;

        var range = clearAll
            ? new TextRange(ed.Document.ContentStart, ed.Document.ContentEnd)
            : ed.Selection;

        range.ClearAllProperties();

        var paragraphs = clearAll
            ? EnumerateParagraphs(ed.Document.Blocks).ToList()
            : GetTargetParagraphs(ed);

        foreach (var p in paragraphs)
            ApplyHeadingStyleToParagraph(p, "Body", _activeTab.ZoomPercent, true);

        if (clearAll) _activeTab.IsFormatted = false;
        ApplyCaretTypingStyle(ed, "Body", _activeTab.ZoomPercent);
        UpdateStatusBarAndFormatting();
    }

    private void LinkBtn_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopups();
        LinkDisplayTextBox.Text = _activeTab?.Editor.Selection.Text ?? "";
        LinkAddressTextBox.Text = "";
        LinkInsertBtn.IsEnabled = false;
        LinkModalOverlay.Visibility = Visibility.Visible;
        LinkDisplayTextBox.Focus();
    }

    private void LinkAddress_TextChanged(object sender, TextChangedEventArgs e)
        => LinkInsertBtn.IsEnabled = !string.IsNullOrWhiteSpace(LinkAddressTextBox.Text);

    private void LinkCancel_Click(object sender, RoutedEventArgs e)
    {
        LinkModalOverlay.Visibility = Visibility.Collapsed;
        _activeTab?.Editor.Focus();
    }

    private void LinkInsert_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTab == null) return;
        string url = LinkAddressTextBox.Text.Trim();
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            url = "https://" + url;

        string text = string.IsNullOrWhiteSpace(LinkDisplayTextBox.Text) ? url : LinkDisplayTextBox.Text.Trim();

        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            var ed = _activeTab.Editor;
            if (!ed.Selection.IsEmpty)
                ed.Selection.Text = "";

            var insertPos = ed.CaretPosition;
            if (insertPos.Paragraph == null)
            {
                var p = new Paragraph();
                ed.Document.Blocks.Add(p);
                insertPos = p.ContentStart;
            }
            else if (insertPos.Parent is Run run && run.Parent is Hyperlink existingLink)
            {
                insertPos = existingLink.ElementEnd;
            }
            else if (insertPos.Parent is Hyperlink existingLink2)
            {
                insertPos = existingLink2.ElementEnd;
            }

            var link = new Hyperlink(new Run(text), insertPos)
            {
                NavigateUri = uri,
                ToolTip = $"{uri.AbsoluteUri}\nClick to open"
            };

            var afterPos = link.ElementEnd.GetInsertionPosition(LogicalDirection.Forward) ?? link.ElementEnd;
            var trailingSpace = new Run(" ", afterPos);
            ed.CaretPosition = trailingSpace.ContentEnd;
            _activeTab.IsFormatted = true;
            _activeTab.IsModified = true;
        }

        LinkModalOverlay.Visibility = Visibility.Collapsed;
        RenderTabs();
        UpdateStatusBarAndFormatting();
        _activeTab.Editor.Focus();
    }

    private void BuildTablePickerGrid()
    {
        for (int r = 0; r < 5; r++)
        {
            for (int c = 0; c < 5; c++)
            {
                int row = r, col = c;
                var cell = new Border
                {
                    Margin = new Thickness(3),
                    CornerRadius = new CornerRadius(4),
                    BorderThickness = new Thickness(1),
                    Cursor = Cursors.Hand
                };
                cell.SetResourceReference(Border.BackgroundProperty, "HoverBgBrush");
                cell.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");

                cell.MouseEnter += (_, _) => HighlightTableCells(row + 1, col + 1);
                cell.MouseLeftButtonDown += (_, _) => InsertTable(row + 1, col + 1);

                _tableCells[r, c] = cell;
                TableGrid.Children.Add(cell);
            }
        }
    }

    private void HighlightTableCells(int rows, int cols)
    {
        TableSizeLabel.Text = $"Insert table ({cols} × {rows})";
        var accent = (Brush)Application.Current.Resources["AccentBrush"];
        var normalBg = (Brush)Application.Current.Resources["HoverBgBrush"];
        var normalBorder = (Brush)Application.Current.Resources["BorderSubtleBrush"];

        for (int r = 0; r < 5; r++)
        {
            for (int c = 0; c < 5; c++)
            {
                bool selected = r < rows && c < cols;
                _tableCells[r, c].BorderBrush = selected ? accent : normalBorder;
                _tableCells[r, c].Background = selected
                    ? new SolidColorBrush(Color.FromArgb(55, 0, 103, 192))
                    : normalBg;
            }
        }
    }

    private void InsertDefaultTable_Click(object sender, RoutedEventArgs e) => InsertTable(3, 3);

    private void InsertTable(int rows, int cols)
    {
        CloseAllPopups();
        if (_activeTab == null) return;

        var table = new Table { CellSpacing = 0, BorderThickness = new Thickness(1) };
        table.SetResourceReference(Table.BorderBrushProperty, "BorderSubtleBrush");

        var group = new TableRowGroup();
        for (int r = 0; r < rows; r++)
        {
            var tr = new TableRow();
            for (int c = 0; c < cols; c++)
            {
                var cell = new TableCell(new Paragraph(new Run(" ")))
                {
                    BorderThickness = new Thickness(0.5),
                    Padding = new Thickness(8, 6, 8, 6)
                };
                cell.SetResourceReference(TableCell.BorderBrushProperty, "BorderSubtleBrush");
                tr.Cells.Add(cell);
            }
            group.Rows.Add(tr);
        }

        table.RowGroups.Add(group);
        _activeTab.Editor.Document.Blocks.Add(table);
        _activeTab.Editor.Document.Blocks.Add(new Paragraph());
        _activeTab.IsFormatted = true;
        _activeTab.IsModified = true;
        RenderTabs();
        UpdateStatusBarAndFormatting();
        _activeTab.Editor.Focus();
    }

    // ==================== ФАЙЛОВЫЕ ОПЕРАЦИИ (.txtz / .txt / .md / .rtf) ====================

    private void MainWindow_PreviewDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private void MainWindow_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            foreach (var f in files.Where(File.Exists))
                OpenFileByPath(f);
        }
    }

    private void NewTab_Click(object sender, RoutedEventArgs e) { CloseAllPopups(); CreateNewTab(); }
    private void NewMarkdownTab_Click(object sender, RoutedEventArgs e) { CloseAllPopups(); CreateNewTab("Untitled.md", null, true); }
    private void NewWindow_Click(object sender, RoutedEventArgs e) { CloseAllPopups(); new MainWindow().Show(); }

    private void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopups();
        var dlg = new OpenFileDialog
        {
            Filter = "Compact & Text Files|*.txtz;*.txt;*.md;*.rtf|Compact Text (*.txtz)|*.txtz|Plain Text (*.txt)|*.txt|Markdown (*.md)|*.md|Rich Text (*.rtf)|*.rtf|All Files (*.*)|*.*"
        };
        if (dlg.ShowDialog() != true) return;
        OpenFileByPath(dlg.FileName);
    }

    private void OpenFileByPath(string filePath)
    {
        bool isTxtz = filePath.EndsWith(".txtz", StringComparison.OrdinalIgnoreCase);
        bool isRtf = filePath.EndsWith(".rtf", StringComparison.OrdinalIgnoreCase);
        bool isMd = filePath.EndsWith(".md", StringComparison.OrdinalIgnoreCase);

        string loadedText = string.Empty;
        byte[]? loadedRtfBytes = null;
        long loadedBytes;

        // 1. Сначала читаем и проверяем файл, не трогая вкладки
        try
        {
            if (isTxtz)
            {
                if (!CompactSave.Load(filePath, out loadedText, out loadedBytes))
                {
                    MessageBox.Show("Failed to open .txtz file (corrupted data).",
                        "Open", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
            }
            else if (isRtf)
            {
                loadedRtfBytes = File.ReadAllBytes(filePath);
                loadedBytes = loadedRtfBytes.Length;
            }
            else
            {
                loadedText = File.ReadAllText(filePath);
                loadedBytes = new FileInfo(filePath).Length;
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not open file:\n{ex.Message}", "Open", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        // 2. Только после успешного чтения создаём или переиспользуем вкладку
        bool reuseCurrent = _tabs.Count == 1 && _activeTab != null &&
                            _activeTab.FilePath == null && !_activeTab.IsModified &&
                            string.IsNullOrEmpty(GetPlainText(_activeTab.Editor));

        if (!reuseCurrent)
            CreateNewTab(Path.GetFileName(filePath), filePath, isMd);

        if (_activeTab == null) return;

        _suppressTextChanged = true;
        try
        {
            if (isRtf && loadedRtfBytes != null)
            {
                using var ms = new MemoryStream(loadedRtfBytes);
                new TextRange(_activeTab.Editor.Document.ContentStart, _activeTab.Editor.Document.ContentEnd)
                    .Load(ms, DataFormats.Rtf);
                _activeTab.IsFormatted = true;
            }
            else
            {
                SetPlainText(_activeTab.Editor, loadedText);
                ApplyFontToTab(_activeTab, true);
                _activeTab.IsFormatted = isMd;
            }

            _activeTab.FilePath = filePath;
            _activeTab.Title = Path.GetFileName(filePath);
            _activeTab.LastSavedBytes = loadedBytes;
            _activeTab.LastSavedText = GetPlainText(_activeTab.Editor);
            _activeTab.IsModified = false;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not parse file:\n{ex.Message}", "Open", MessageBoxButton.OK, MessageBoxImage.Error);
            if (!reuseCurrent) ForceCloseTab(_activeTab);
            return;
        }
        finally
        {
            _suppressTextChanged = false;
        }

        if (!_recentFiles.Contains(filePath)) _recentFiles.Insert(0, filePath);
        RenderTabs();
        UpdateStatusBarAndFormatting();
    }

    private void ShowRecent_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopups();
        string msg = _recentFiles.Count == 0 ? "No recent files yet." : string.Join("\n", _recentFiles.Take(10));
        MessageBox.Show(msg, "Recent files", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopups();
        if (_activeTab == null) return;
        if (string.IsNullOrEmpty(_activeTab.FilePath)) SaveTabAs(_activeTab);
        else SaveTabToFile(_activeTab, _activeTab.FilePath);
    }

    private void SaveAs_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopups();
        if (_activeTab != null) SaveTabAs(_activeTab);
    }

    private void SaveAll_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopups();
        foreach (var tab in _tabs)
        {
            if (string.IsNullOrEmpty(tab.FilePath)) SaveTabAs(tab);
            else SaveTabToFile(tab, tab.FilePath);
        }
    }

    private bool SaveTabAs(NotepadTab tab)
    {
        string defaultName = string.IsNullOrEmpty(tab.FilePath)
            ? GetSavePromptFileName(tab)
            : Path.GetFileName(tab.FilePath);

        var dlg = new SaveFileDialog
        {
            FileName = defaultName,
            DefaultExt = ".txtz",
            Filter = "Compact Text (*.txtz)|*.txtz|Plain Text (*.txt)|*.txt|Markdown (*.md)|*.md|Rich Text (*.rtf)|*.rtf|All Files (*.*)|*.*",
            FilterIndex = 1
        };

        if (!string.IsNullOrEmpty(tab.FilePath))
        {
            string ext = Path.GetExtension(tab.FilePath).ToLowerInvariant();
            dlg.FilterIndex = ext switch
            {
                ".txtz" => 1,
                ".txt" => 2,
                ".md" => 3,
                ".rtf" => 4,
                _ => 1
            };
        }

        return dlg.ShowDialog() == true && SaveTabToFile(tab, dlg.FileName);
    }

    private bool SaveTabToFile(NotepadTab tab, string path)
    {
        try
        {
            if (path.EndsWith(".txtz", StringComparison.OrdinalIgnoreCase))
            {
                string plain = GetPlainText(tab.Editor);
                if (!CompactSave.Save(path, plain, out long bytes))
                {
                    MessageBox.Show("Failed to save .txtz file.", "Save", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }
                tab.LastSavedBytes = bytes;
            }
            else if (path.EndsWith(".rtf", StringComparison.OrdinalIgnoreCase))
            {
                using var fs = File.Create(path);
                new TextRange(tab.Editor.Document.ContentStart, tab.Editor.Document.ContentEnd)
                    .Save(fs, DataFormats.Rtf);
                tab.LastSavedBytes = fs.Length;
            }
            else
            {
                string plain = GetPlainText(tab.Editor);
                File.WriteAllText(path, plain, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                tab.LastSavedBytes = new FileInfo(path).Length;
            }

            tab.FilePath = path;
            tab.Title = Path.GetFileName(path);
            tab.LastSavedText = GetPlainText(tab.Editor);
            tab.IsModified = false;
            if (!_recentFiles.Contains(path)) _recentFiles.Insert(0, path);
            RenderTabs();
            UpdateStatusBarAndFormatting();
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not save file:\n{ex.Message}", "Save", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private void PageSetup_Click(object sender, RoutedEventArgs e) { CloseAllPopups(); Print_Click(sender, e); }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopups();
        if (_activeTab == null) return;
        var pd = new PrintDialog();
        if (pd.ShowDialog() == true)
            pd.PrintDocument(((IDocumentPaginatorSource)_activeTab.Editor.Document).DocumentPaginator, _activeTab.Title);
    }

    private void CloseActiveTab_Click(object sender, RoutedEventArgs e) { CloseAllPopups(); if (_activeTab != null) CloseTab(_activeTab); }
    private void ExitApp_Click(object sender, RoutedEventArgs e) => Close();

    private void Undo_Click(object sender, RoutedEventArgs e) { CloseAllPopups(); _activeTab?.Editor.Undo(); }
    private void Cut_Click(object sender, RoutedEventArgs e) { CloseAllPopups(); _activeTab?.Editor.Cut(); }
    private void Copy_Click(object sender, RoutedEventArgs e) { CloseAllPopups(); _activeTab?.Editor.Copy(); }
    private void Paste_Click(object sender, RoutedEventArgs e) { CloseAllPopups(); _activeTab?.Editor.Paste(); }
    private void Delete_Click(object sender, RoutedEventArgs e) { CloseAllPopups(); if (_activeTab != null) _activeTab.Editor.Selection.Text = ""; }
    private void SelectAll_Click(object sender, RoutedEventArgs e) { CloseAllPopups(); _activeTab?.Editor.SelectAll(); }

    private void InsertTimeDate_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopups();
        if (_activeTab != null) _activeTab.Editor.CaretPosition.InsertTextInRun(DateTime.Now.ToString("HH:mm dd.MM.yyyy"));
    }

    private void SearchBing_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopups();
        string q = _activeTab?.Editor.Selection.Text.Trim() ?? "";
        if (!string.IsNullOrEmpty(q))
            OpenExternalUri(new Uri($"https://www.bing.com/search?q={Uri.EscapeDataString(q)}"));
    }

    private void OpenFind_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopups();
        FindBar.Visibility = Visibility.Visible;
        ReplaceInput.Visibility = Visibility.Collapsed;
        ReplaceExecBtn.Visibility = Visibility.Collapsed;
        FindInput.Focus();
    }

    private void OpenReplace_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopups();
        FindBar.Visibility = Visibility.Visible;
        ReplaceInput.Visibility = Visibility.Visible;
        ReplaceExecBtn.Visibility = Visibility.Visible;
        FindInput.Focus();
    }

    private void CloseFindBar_Click(object sender, RoutedEventArgs e) => FindBar.Visibility = Visibility.Collapsed;

    private void FindNext_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopups();
        if (_activeTab == null || string.IsNullOrEmpty(FindInput.Text)) return;
        var ed = _activeTab.Editor;
        string query = FindInput.Text;

        TextPointer? p = ed.CaretPosition;
        while (p != null)
        {
            if (p.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text)
            {
                string run = p.GetTextInRun(LogicalDirection.Forward);
                int idx = run.IndexOf(query, StringComparison.OrdinalIgnoreCase);
                if (idx >= 0)
                {
                    var s = p.GetPositionAtOffset(idx);
                    var en = s?.GetPositionAtOffset(query.Length);
                    if (s != null && en != null)
                    {
                        ed.Selection.Select(s, en);
                        ed.Focus();
                        return;
                    }
                }
            }
            p = p.GetNextContextPosition(LogicalDirection.Forward);
        }
    }

    private void ReplaceExec_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTab == null) return;
        if (!string.IsNullOrEmpty(_activeTab.Editor.Selection.Text) &&
            string.Equals(_activeTab.Editor.Selection.Text, FindInput.Text, StringComparison.OrdinalIgnoreCase))
        {
            _activeTab.Editor.Selection.Text = ReplaceInput.Text;
        }
        FindNext_Click(sender, e);
    }

    private void GoTo_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopups();
        OpenFind_Click(sender, e);
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => ChangeZoom(10);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => ChangeZoom(-10);
    private void ZoomReset_Click(object sender, RoutedEventArgs e) => SetZoom(100);

    private void ChangeZoom(double delta)
    {
        if (_activeTab != null) SetZoom(Math.Clamp(_activeTab.ZoomPercent + delta, 50, 400));
    }

    private void SetZoom(double percent)
    {
        CloseAllPopups();
        if (_activeTab == null) return;
        _activeTab.ZoomPercent = percent;
        ApplyFontToTab(_activeTab, false);
        UpdateStatusBarAndFormatting();
    }

    private void ToggleStatusBar_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopups();
        bool visible = StatusBarBorder.Visibility != Visibility.Visible;
        StatusBarBorder.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        StatusBarCheckMark.Text = visible ? "✓" : "";
    }

    private void ToggleWordWrap_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopups();
        _wordWrapEnabled = !_wordWrapEnabled;
        WordWrapToggle.IsChecked = _wordWrapEnabled;
        ApplyWordWrapAll();
    }

    private void ToggleFormattingBar_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopups();
        bool visible = FormattingToolbar.Visibility != Visibility.Visible;
        FormattingToolbar.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        FormattingToggle.IsChecked = visible;
        MarkdownCheckMark.Text = visible ? "✓" : "";
    }

    // ==================== НАСТРОЙКИ ====================

    private void OpenSettings_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopups();
        SettingsRoot.Visibility = Visibility.Visible;
    }

    private void OpenFontSettings_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopups();
        SettingsRoot.Visibility = Visibility.Visible;
        FontExpander.IsExpanded = true;
    }

    private void CloseSettings_Click(object sender, RoutedEventArgs e)
    {
        SettingsRoot.Visibility = Visibility.Collapsed;
        _activeTab?.Editor.Focus();
    }

    private void ThemeRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || sender is not RadioButton rb) return;
        App.ApplyTheme(rb.Tag?.ToString() ?? "Light");
    }

    private void FontSetting_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;

        if (FontFamilyCombo.SelectedItem is string familyName && !string.IsNullOrWhiteSpace(familyName))
            _fontFamilyName = familyName;

        if (FontSizeCombo.SelectedItem is int sizeInt)
            _baseFontSize = sizeInt;

        bool styleChanged = sender == FontStyleCombo;
        if (FontStyleCombo.SelectedItem is ComboBoxItem styleItem)
        {
            string s = styleItem.Content?.ToString() ?? "Regular";
            _baseFontWeight = s.Contains("Bold") ? FontWeights.Bold : FontWeights.Normal;
            _baseFontStyle = s.Contains("Italic") ? FontStyles.Italic : FontStyles.Normal;
        }

        UpdateFontPreview();

        foreach (var tab in _tabs)
            ApplyFontToTab(tab, styleChanged);
    }

    private void WordWrapToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _wordWrapEnabled = WordWrapToggle.IsChecked == true;
        ApplyWordWrapAll();
    }

    private void FormattingToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        bool on = FormattingToggle.IsChecked == true;
        FormattingToolbar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        MarkdownCheckMark.Text = on ? "✓" : "";
    }

    private void SpellCheckToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _spellCheckEnabled = SpellCheckToggle.IsChecked == true;
        foreach (var tab in _tabs) SpellCheck.SetIsEnabled(tab.Editor, _spellCheckEnabled);
    }

    private void AutocorrectToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _autocorrectEnabled = AutocorrectToggle.IsChecked == true;
    }

    private void SettingsLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn)
            MessageBox.Show($"{btn.Content}\n\nCompact .txtz format: adaptive arithmetic coding (2–5 bits/char vs 16 bits UTF-8).",
                "About", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void SettingsFeedback_Click(object sender, RoutedEventArgs e)
        => MessageBox.Show("Feedback feature placeholder.", "Send feedback", MessageBoxButton.OK, MessageBoxImage.Information);

    private void SettingsHelp_Click(object sender, RoutedEventArgs e)
        => MessageBox.Show("Shortcuts:\nCtrl+N — New tab\nCtrl+O — Open (.txtz / .txt / .md / .rtf)\nCtrl+S — Save\nCtrl+Shift+S — Save as\nCtrl+Y — Redo\nCtrl+F / Ctrl+H — Find & Replace\nCtrl+K — Insert link\nF5 — Time/Date", "Help");

    private void ApplyWordWrapAll()
    {
        WordWrapCheckMark.Text = _wordWrapEnabled ? "✓" : "";
        foreach (var tab in _tabs) ApplyWordWrapToEditor(tab.Editor);
    }

    private void ApplyWordWrapToEditor(RichTextBox ed)
    {
        ed.HorizontalScrollBarVisibility = _wordWrapEnabled ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        ed.Document.PageWidth = _wordWrapEnabled ? double.NaN : 4000;
    }

    // ==================== ОКНО "NEW IN NOTEPAD" С АНИМАЦИЕЙ ====================

    private void WhatsNew_Click(object sender, RoutedEventArgs e)
    {
        CloseAllPopups();
        if (WhatsNewOverlay.Visibility == Visibility.Visible)
        {
            CloseWhatsNew();
            return;
        }
        OpenWhatsNew();
    }

    private void OpenWhatsNew()
    {
        _whatsNewAnimVersion++;
        WhatsNewDot.Visibility = Visibility.Collapsed;
        WhatsNewOverlay.Visibility = Visibility.Visible;

        var group = (TransformGroup)WhatsNewCard.RenderTransform;
        var translate = (TranslateTransform)group.Children[0];
        var scale = (ScaleTransform)group.Children[1];
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        WhatsNewOverlay.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
        WhatsNewCard.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
        translate.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(-18, 0, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.96, 1.0, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.96, 1.0, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
    }

    private void CloseWhatsNew()
    {
        if (WhatsNewOverlay.Visibility != Visibility.Visible) return;

        int animVersion = ++_whatsNewAnimVersion;
        var group = (TransformGroup)WhatsNewCard.RenderTransform;
        var translate = (TranslateTransform)group.Children[0];
        var scale = (ScaleTransform)group.Children[1];
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };

        var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease };
        fadeOut.Completed += (_, _) =>
        {
            if (_whatsNewAnimVersion == animVersion)
            {
                WhatsNewOverlay.Visibility = Visibility.Collapsed;
                _activeTab?.Editor.Focus();
            }
        };

        WhatsNewOverlay.BeginAnimation(OpacityProperty, fadeOut);
        translate.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(0, -10, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(1.0, 0.97, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(1.0, 0.97, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
    }

    private void WhatsNewClose_Click(object sender, RoutedEventArgs e) => CloseWhatsNew();
    private void WhatsNewBackdrop_MouseDown(object sender, MouseButtonEventArgs e) => CloseWhatsNew();
    private void WhatsNewCard_MouseDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

    private void WhatsNewTab1_Click(object sender, RoutedEventArgs e) => SelectWhatsNewTab(1);
    private void WhatsNewTab2_Click(object sender, RoutedEventArgs e) => SelectWhatsNewTab(2);

    private void SelectWhatsNewTab(int index)
    {
        bool first = index == 1;

        WhatsNewTab1Pill.Visibility = first ? Visibility.Visible : Visibility.Hidden;
        WhatsNewTab2Pill.Visibility = first ? Visibility.Hidden : Visibility.Visible;

        if (first)
        {
            WhatsNewTab1Btn.SetResourceReference(Button.BackgroundProperty, "HoverBgBrush");
            WhatsNewTab2Btn.ClearValue(Button.BackgroundProperty);
            WhatsNewIllustration1.Visibility = Visibility.Visible;
            WhatsNewIllustration2.Visibility = Visibility.Collapsed;
            WhatsNewPreviewTitle.Text = "Your essential text editor, elevated";
            WhatsNewPreviewDesc.Text = "The Notepad that you know, with flexible formatting, adaptive .txtz compression, and a distraction-free space for everyday notes.";
        }
        else
        {
            WhatsNewTab2Btn.SetResourceReference(Button.BackgroundProperty, "HoverBgBrush");
            WhatsNewTab1Btn.ClearValue(Button.BackgroundProperty);
            WhatsNewIllustration1.Visibility = Visibility.Collapsed;
            WhatsNewIllustration2.Visibility = Visibility.Visible;
            WhatsNewPreviewTitle.Text = "Lightweight formatting & .txtz";
            WhatsNewPreviewDesc.Text = "Save documents in compact .txtz (2–5 bits/char using adaptive arithmetic coding) or format your notes with headings, lists, links, and tables.";
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var translate = (TranslateTransform)WhatsNewPreviewCard.RenderTransform;
        WhatsNewPreviewCard.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0.4, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
        translate.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
    }

    // ==================== ОКНО И ГОРЯЧИЕ КЛАВИШИ ====================

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        RootGrid.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        MaxRestorePath.Data = WindowState == WindowState.Maximized
            ? Geometry.Parse("M2.5,0.5 H9.5 V7.5 M0.5,2.5 H7.5 V9.5 H0.5 Z")
            : Geometry.Parse("M0.5,0.5 H9.5 V9.5 H0.5 Z");
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.N: NewTab_Click(sender, e); e.Handled = true; break;
                case Key.O: OpenFile_Click(sender, e); e.Handled = true; break;
                case Key.S: Save_Click(sender, e); e.Handled = true; break;
                case Key.P: Print_Click(sender, e); e.Handled = true; break;
                case Key.W: CloseActiveTab_Click(sender, e); e.Handled = true; break;
                case Key.Y: _activeTab?.Editor.Redo(); e.Handled = true; break;
                case Key.B: Bold_Click(sender, e); e.Handled = true; break;
                case Key.I: Italic_Click(sender, e); e.Handled = true; break;
                case Key.E: SearchBing_Click(sender, e); e.Handled = true; break;
                case Key.F: OpenFind_Click(sender, e); e.Handled = true; break;
                case Key.H: OpenReplace_Click(sender, e); e.Handled = true; break;
                case Key.G: GoTo_Click(sender, e); e.Handled = true; break;
                case Key.K: LinkBtn_Click(sender, e); e.Handled = true; break;
                case Key.OemPlus: case Key.Add: ChangeZoom(10); e.Handled = true; break;
                case Key.OemMinus: case Key.Subtract: ChangeZoom(-10); e.Handled = true; break;
                case Key.D0: SetZoom(100); e.Handled = true; break;
            }
        }
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            switch (e.Key)
            {
                case Key.N: NewWindow_Click(sender, e); e.Handled = true; break;
                case Key.S: SaveAs_Click(sender, e); e.Handled = true; break;
                case Key.W: Close_Click(sender, e); e.Handled = true; break;
            }
        }
        else if (mods == (ModifierKeys.Control | ModifierKeys.Alt))
        {
            if (e.Key == Key.S) { SaveAll_Click(sender, e); e.Handled = true; }
        }
        else if (mods == ModifierKeys.None)
        {
            switch (e.Key)
            {
                case Key.F3: FindNext_Click(sender, e); e.Handled = true; break;
                case Key.F5: InsertTimeDate_Click(sender, e); e.Handled = true; break;
                case Key.Escape:
                    CloseAllPopups();
                    LinkModalOverlay.Visibility = Visibility.Collapsed;
                    FindBar.Visibility = Visibility.Collapsed;
                    if (SaveChangesModalOverlay.Visibility == Visibility.Visible)
                        SavePromptCancel_Click(sender, e);
                    if (WhatsNewOverlay.Visibility == Visibility.Visible)
                        CloseWhatsNew();
                    break;
            }
        }
    }

    // Точный round-trip текста без лишнего перевода строки, который WPF добавляет в конец FlowDocument
    private static string GetPlainText(RichTextBox ed)
    {
        string text = new TextRange(ed.Document.ContentStart, ed.Document.ContentEnd).Text;
        if (text.EndsWith("\r\n", StringComparison.Ordinal))
            text = text[..^2];
        return text;
    }

    private static void SetPlainText(RichTextBox ed, string content)
    {
        ed.Document.Blocks.Clear();
        string normalized = content.Replace("\r\n", "\n").Replace("\r", "\n");
        string[] lines = normalized.Split('\n');
        foreach (string line in lines)
            ed.Document.Blocks.Add(new Paragraph(new Run(line)) { Margin = new Thickness(0) });
    }
}