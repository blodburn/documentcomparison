using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using DocumentCompare.Avalonia.Engine;
using DocumentCompare.Avalonia.Localization;

namespace DocumentCompare.Avalonia.Views;

internal sealed class PdfOcrReviewDialog : Window
{
    private PdfOcrReviewDialog(PdfOcrReviewPage page, UiLanguage language, Bitmap preview)
    {
        string T(string ko, string en) => UiLocalization.T(language, ko, en);
        Title = T("OCR 결과 검수", "Review OCR result");
        Width = 1080;
        Height = 720;
        MinWidth = 640;
        MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var editor = new TextBox
        {
            Text = page.Text,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var blank = new CheckBox { Content = T("내용이 없는 페이지임을 확인했습니다.", "I confirm that this page is blank.") };
        var accept = new Button { Content = T("확정 및 계속", "Approve and continue"), MinWidth = 130 };
        var cancel = new Button { Content = T("비교 취소", "Cancel comparison"), MinWidth = 110 };
        var restore = new Button { Content = T("인식 원문 복원", "Restore OCR text"), MinWidth = 120 };
        void Refresh() => accept.IsEnabled = blank.IsChecked == true || !string.IsNullOrWhiteSpace(editor.Text);
        editor.TextChanged += (_, _) => Refresh();
        blank.IsCheckedChanged += (_, _) =>
        {
            editor.IsEnabled = blank.IsChecked != true;
            Refresh();
        };
        restore.Click += (_, _) => { blank.IsChecked = false; editor.Text = page.Text; Refresh(); };
        accept.Click += (_, _) =>
        {
            if (blank.IsChecked == true) Close(string.Empty);
            else if (!string.IsNullOrWhiteSpace(editor.Text)) Close(editor.Text);
        };
        cancel.Click += (_, _) => Close(null);
        Refresh();

        var root = new Grid
        {
            Margin = new Thickness(16),
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto")
        };
        var title = new TextBlock
        {
            Text = $"{page.FileName}   ·   {page.PageNumber}/{page.PageCount}   ·   OCR {page.Confidence:P0}",
            FontWeight = FontWeight.SemiBold,
            FontSize = 17,
            TextWrapping = TextWrapping.Wrap
        };
        root.Children.Add(title);
        var hint = new TextBlock
        {
            Text = page.Confidence < .55f
                ? T("인식 신뢰도가 낮습니다. 원본을 확인하고 모든 오류를 수정하십시오.",
                    "Low recognition confidence. Check the original and correct all errors.")
                : T("왼쪽 원본과 오른쪽 텍스트를 비교하십시오. 확정한 텍스트만 비교에 사용합니다.",
                    "Check the original against the text. Only approved text is used for comparison."),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 10)
        };
        Grid.SetRow(hint, 1); root.Children.Add(hint);

        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,*") };
        var left = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        left.Children.Add(new TextBlock { Text = T("원본 페이지", "Original page"), Margin = new Thickness(0, 0, 0, 5) });
        var scroll = new ScrollViewer
        {
            Content = new Image { Source = preview, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Top }
        };
        Grid.SetRow(scroll, 1); left.Children.Add(scroll);
        columns.Children.Add(left);
        var right = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        right.Children.Add(new TextBlock { Text = T("OCR 추출 텍스트 (수정 가능)", "OCR text (editable)"), Margin = new Thickness(0, 0, 0, 5) });
        Grid.SetRow(editor, 1); right.Children.Add(editor);
        Grid.SetColumn(right, 2); columns.Children.Add(right);
        Grid.SetRow(columns, 2); root.Children.Add(columns);
        Grid.SetRow(blank, 3); root.Children.Add(blank);
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 10, 0, 0),
            Children = { restore, cancel, accept }
        };
        Grid.SetRow(buttons, 4); root.Children.Add(buttons);
        Content = root;
    }

    internal static async Task<string?> ShowAsync(Window owner, PdfOcrReviewPage page,
        UiLanguage language, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var stream = new MemoryStream(page.PreviewBmp, writable: false);
        using var bitmap = new Bitmap(stream);
        var dialog = new PdfOcrReviewDialog(page, language, bitmap);
        using var registration = token.Register(() => Dispatcher.UIThread.Post(() =>
        {
            if (dialog.IsVisible) dialog.Close(null);
        }));
        var result = await dialog.ShowDialog<string?>(owner);
        token.ThrowIfCancellationRequested();
        return result;
    }
}
