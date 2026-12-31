using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using FourNect.Core.Localization;

namespace FourNect.Services;

/// <summary>
/// Lossless live WPF logical-tree localizer.
/// Snapshots each control's original Russian text on first visit via attached properties
/// and switches cleanly between Russian and English across all tabs, collapsed panels, expanders, and popups.
/// </summary>
public static class WpfUiLocalizer
{
    private static readonly DependencyProperty OriginalTextProperty =
        DependencyProperty.RegisterAttached("OriginalText", typeof(string), typeof(WpfUiLocalizer), new PropertyMetadata(null));

    private static readonly DependencyProperty OriginalContentProperty =
        DependencyProperty.RegisterAttached("OriginalContent", typeof(string), typeof(WpfUiLocalizer), new PropertyMetadata(null));

    private static readonly DependencyProperty OriginalHeaderProperty =
        DependencyProperty.RegisterAttached("OriginalHeader", typeof(string), typeof(WpfUiLocalizer), new PropertyMetadata(null));

    private static readonly DependencyProperty OriginalToolTipProperty =
        DependencyProperty.RegisterAttached("OriginalToolTip", typeof(string), typeof(WpfUiLocalizer), new PropertyMetadata(null));

    private static readonly DependencyProperty OriginalTitleProperty =
        DependencyProperty.RegisterAttached("OriginalTitle", typeof(string), typeof(WpfUiLocalizer), new PropertyMetadata(null));

    public static void Apply(DependencyObject root)
    {
        var visited = new HashSet<DependencyObject>();
        Walk(root, visited);
    }

    private static void Walk(DependencyObject node, HashSet<DependencyObject> visited)
    {
        if (node == null || !visited.Add(node))
            return;

        if (node is Window win)
        {
            TranslateAttached(win, OriginalTitleProperty, win.Title, v => win.Title = v);
        }

        if (node is TextBlock tb)
        {
            TranslateAttached(tb, OriginalTextProperty, tb.Text, v => tb.Text = v);
        }

        if (node is HeaderedContentControl hcc)
        {
            if (hcc.Header is string headerStr)
                TranslateAttached(hcc, OriginalHeaderProperty, headerStr, v => hcc.Header = v);
            else if (hcc.Header is DependencyObject headerObj)
                Walk(headerObj, visited);
        }

        if (node is ContentControl cc)
        {
            if (cc.Content is string contentStr)
                TranslateAttached(cc, OriginalContentProperty, contentStr, v => cc.Content = v);
            else if (cc.Content is DependencyObject contentObj)
                Walk(contentObj, visited);
        }

        if (node is FrameworkElement fe && fe.ToolTip is string tipStr)
        {
            TranslateAttached(fe, OriginalToolTipProperty, tipStr, v => fe.ToolTip = v);
        }

        if (node is Popup popup && popup.Child != null)
        {
            Walk(popup.Child, visited);
        }

        foreach (object child in LogicalTreeHelper.GetChildren(node))
        {
            if (child is DependencyObject dep)
                Walk(dep, visited);
        }
    }

    private static void TranslateAttached(
        DependencyObject obj,
        DependencyProperty originalProp,
        string? currentValue,
        Action<string> setter)
    {
        string? original = obj.GetValue(originalProp) as string;
        if (original == null)
        {
            if (string.IsNullOrEmpty(currentValue) || !AppLocalizer.HasTranslation(currentValue))
                return;

            original = currentValue;
            obj.SetValue(originalProp, original);
        }

        string target = AppLocalizer.IsEnglish ? AppLocalizer.TranslateExact(original) : original;
        if (!string.Equals(currentValue, target, StringComparison.Ordinal))
            setter(target);
    }
}
