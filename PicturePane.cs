using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MyMuse;

public partial class MainWindow
{
    int pictureIndex;
    bool hidePreview, comparing;

    void SyncStage()
    {
        bool image = pictures.Count > 0 && !hidePreview;
        bool code = !image || activeFile != null || excerptPath != null || proposal != null;
        bool split = image && code;
        CodeHost.Visibility = ShowIf(code);
        ImageHost.Visibility = ShowIf(image);
        ImageSplitter.Visibility = ShowIf(split);
        PinButton.Visibility = ShowIf(pictures.Count > 0);
        double fraction = Math.Clamp(layout.Image, .15, .8);
        CodeRow.MinHeight = !code ? 0 : proposal != null ? 235 : 145;
        ImageRow.MinHeight = image ? 135 : 0;
        CodeRow.Height = code ? new GridLength(split ? 1 - fraction : 1, GridUnitType.Star) : new GridLength(0);
        ImageGrip.Height = new GridLength(split ? 1 : 0);
        ImageRow.Height = image ? new GridLength(split ? fraction : 1, GridUnitType.Star) : new GridLength(0);
    }

    void SyncPictures()
    {
        ImageList.Children.Clear();
        PictureGrid.Children.Clear();
        int count = pictures.Count;
        if (count < 2) comparing = false;
        PrevPic.Visibility = NextPic.Visibility = PairButton.Visibility = ShowIf(count > 1);
        PictureCount.Text = count == 0 ? "첨부 이미지" : $"첨부 이미지   {count}";
        PictureTitle.Text = "";
        pictureIndex = Math.Clamp(pictureIndex, 0, Math.Max(0, count - 1));
        if (count == 0)
        {
            hidePreview = false;
            ImageList.Children.Add(AddPicture);
            SyncStage();
            return;
        }
        int partner = (pictureIndex + 1) % count;
        var active = pictures[pictureIndex];
        PictureTitle.Text = comparing ? active.Name + "   /   " + pictures[partner].Name : active.Name + "    " + active.Size;
        PictureTitle.ToolTip = PictureTitle.Text;
        PairButton.SetResourceReference(ForegroundProperty, comparing ? "Accent" : "Quiet");
        foreach (int i in Enumerable.Range(0, count))
        {
            var image = pictures[i];
            var button = Btn("", () => SelectPicture(i));
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Padding = new Thickness(8, 5, 8, 5);
            button.ToolTip = image.Name + " · " + image.Size;
            if (!hidePreview && (i == pictureIndex || comparing && i == partner)) button.SetResourceReference(BackgroundProperty, "Active");
            var row = new DockPanel();
            var thumbnail = new Image { Source = image.Preview, Width = 45, Height = 32, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 10, 0) };
            RenderOptions.SetBitmapScalingMode(thumbnail, BitmapScalingMode.HighQuality);
            row.Children.Add(thumbnail);
            var description = new StackPanel();
            description.Children.Add(new TextBlock { Text = image.Name, TextTrimming = TextTrimming.CharacterEllipsis });
            description.Children.Add(new TextBlock { Text = image.Size, Style = (Style)FindResource("Sub") });
            row.Children.Add(description);
            button.Content = row;
            ImageList.Children.Add(button);
        }
        PictureGrid.Columns = comparing ? 2 : 1;
        foreach (int index in comparing ? new[] { pictureIndex, partner } : new[] { pictureIndex })
        {
            var source = pictures[index];
            var image = new Image { Source = source.Preview, Stretch = Stretch.Uniform, ToolTip = source.Name + " · 두 번 눌러 확대", Margin = new Thickness(4, 0, 4, 0) };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            image.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) Zoom(source); };
            PictureGrid.Children.Add(image);
        }
        SyncStage();
    }
    void SelectPicture(int index)
    {
        if (pictures.Count == 0) return;
        pictureIndex = (index + pictures.Count) % pictures.Count;
        hidePreview = false;
        SyncPictures();
    }
    void ToggleImage(object s, RoutedEventArgs e) { hidePreview = !hidePreview; SyncPictures(); }
    void PrevImage(object s, RoutedEventArgs e) => SelectPicture(pictureIndex - 1);
    void NextImage(object s, RoutedEventArgs e) => SelectPicture(pictureIndex + 1);
    void SideBySide(object s, RoutedEventArgs e) { comparing = !comparing; SyncPictures(); }
    void InspectActive(object s, RoutedEventArgs e)
    {
        if (pictureIndex < pictures.Count && cancel == null) InspectImage(pictureIndex);
    }
    void OpenInspection(object sender, RoutedEventArgs e)
    {
        if (cancel != null || pictureIndex >= pictures.Count) return;
        var window = new InspectionWindow(this, pictures, pictureIndex, engine.Ready && options.Vision ? engine : null,
            options.Context, Input.Text.Trim(), lifetime.Token);
        window.ShowDialog();
    }
    void ZoomPicture(object s, RoutedEventArgs e)
    {
        if (pictureIndex < pictures.Count) Zoom(pictures[pictureIndex]);
    }
    void Zoom(ScreenImage source)
    {
        var panel = new StackPanel { Margin = new Thickness(12) };
        double width = Math.Min(1400, SystemParameters.WorkArea.Width * .9);
        var window = Dialog(source.Name + " · " + source.Size, panel, width);
        var original = new System.Windows.Media.Imaging.CroppedBitmap(source.Original, source.Region);
        var image = new Image { Source = original, Stretch = Stretch.Uniform, Width = original.PixelWidth };
        var slider = new Slider { Minimum = .02, Maximum = 4, Value = Math.Min(1, (width - 80) / original.PixelWidth), Margin = new Thickness(5, 8, 5, 12) };
        var viewer = new ScrollViewer { Content = image, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = Math.Min(870, SystemParameters.WorkArea.Height * .72) };
        var row = new DockPanel();
        var size = new TextBlock { Width = 70, VerticalAlignment = VerticalAlignment.Center };
        void ChangeZoom() { image.Width = slider.Value * original.PixelWidth; size.Text = $"{slider.Value:P0}"; }
        slider.ValueChanged += (_, _) => ChangeZoom();
        ChangeZoom();
        row.Children.Add(size);
        row.Children.Add(Btn("실제 크기", () => slider.Value = 1));
        row.Children.Add(Btn("창에 맞춤", () => slider.Value = Math.Min((width - 80) / original.PixelWidth, (viewer.Height - 16) / original.PixelHeight)));
        row.Children.Add(slider);
        panel.Children.Add(row);
        panel.Children.Add(viewer);
        window.ShowDialog();
    }
}
