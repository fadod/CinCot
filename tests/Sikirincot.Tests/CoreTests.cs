using System.Drawing.Imaging;
using Sikirincot.Capture;
using Sikirincot.Core;
using Sikirincot.Export;
using Sikirincot.Overlay;

namespace Sikirincot.Tests;

public class AnnotationDocumentTests
{
    [Fact]
    public void Undo_and_redo_restore_annotations_and_selection()
    {
        using var doc = new AnnotationDocument();
        doc.Reset(new Rectangle(0, 0, 100, 100));
        doc.Add(new RectAnnotation(new Rectangle(10, 10, 20, 20), Color.Red, 2));
        doc.SetSelection(new Rectangle(5, 5, 50, 50));

        Assert.True(doc.Undo());
        Assert.Equal(new Rectangle(0, 0, 100, 100), doc.Selection);
        Assert.True(doc.Undo());
        Assert.True(doc.IsEmpty);
        Assert.False(doc.Undo());

        Assert.True(doc.Redo());
        Assert.Single(doc.Items);
        Assert.True(doc.Redo());
        Assert.Equal(new Rectangle(5, 5, 50, 50), doc.Selection);
    }

    [Fact]
    public void A_new_edit_clears_redo()
    {
        using var doc = new AnnotationDocument();
        doc.Reset(new Rectangle(0, 0, 100, 100));
        doc.Add(new RectAnnotation(new Rectangle(1, 1, 5, 5), Color.Red, 2));
        doc.Undo();
        doc.Add(new RectAnnotation(new Rectangle(2, 2, 5, 5), Color.Blue, 2));
        Assert.False(doc.CanRedo);
    }
}

public class ExporterTests
{
    [Fact]
    public void Stamp_time_changes_only_the_bottom_right_corner()
    {
        using var image = new Bitmap(400, 200, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(image)) g.Clear(Color.White);

        Exporter.StampTime(image, new DateTime(2026, 12, 1, 9, 30, 0));

        Assert.NotEqual(Color.White.ToArgb(), image.GetPixel(392, 192).ToArgb());
        Assert.Equal(Color.White.ToArgb(), image.GetPixel(5, 5).ToArgb());
    }
}

public class CaptureTimeTests
{
    [Fact]
    public void Every_capture_carries_its_own_time()
    {
        // The overlay is reused for every capture, so the time must come from the frame, not from app start.
        for (int i = 0; i < 2; i++)
        {
            var before = DateTime.Now;
            using var frame = ScreenCapture.Capture(null);
            Assert.InRange(frame.CapturedAt, before, DateTime.Now);
            Thread.Sleep(20);
        }
    }

    [Fact]
    public void Saved_file_name_uses_the_capture_time()
    {
        var folder = Directory.CreateTempSubdirectory("sikirincot").FullName;
        try
        {
            using var image = new Bitmap(20, 20, PixelFormat.Format24bppRgb);
            var path = Exporter.Save(image, new AppSettings { SaveFolder = folder }, new DateTime(2026, 12, 22, 23, 59, 58));
            Assert.Equal("Sikirincot_2026-12-22_23-59-58.png", Path.GetFileName(path));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}

public class EffectsTests
{
    private static Bitmap Gradient(int w, int h)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppRgb);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                bmp.SetPixel(x, y, Color.FromArgb(x * 255 / w, y * 255 / h, (x + y) % 256));
        return bmp;
    }

    [Fact]
    public void Pixelate_makes_each_block_one_colour()
    {
        using var source = Gradient(64, 64);
        using var result = Effects.Pixelate(source, new Rectangle(0, 0, 64, 64), 16)!;
        Assert.Equal(new Size(64, 64), result.Size);
        var first = result.GetPixel(0, 0);
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
                Assert.Equal(first, result.GetPixel(x, y));
        Assert.NotEqual(first, result.GetPixel(48, 48));
    }

    [Fact]
    public void Dim_scales_every_channel()
    {
        using var source = new Bitmap(4, 4, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(source)) g.Clear(Color.FromArgb(200, 100, 50));
        using var dimmed = Effects.Dim(source, 0.5f);
        var p = dimmed.GetPixel(2, 2);
        Assert.Equal(100, p.R);
        Assert.Equal(50, p.G);
        Assert.Equal(25, p.B);
    }

    [Fact]
    public void Box_redaction_overwrites_pixels_on_export()
    {
        using var source = Gradient(80, 60);
        using var doc = new AnnotationDocument();
        doc.Reset(new Rectangle(10, 10, 60, 40));
        doc.Add(new RedactionAnnotation(RedactionKind.Box, new Rectangle(20, 20, 10, 10), source, 0));

        using var output = Exporter.Flatten(source, doc);
        Assert.Equal(new Size(60, 40), output.Size);
        for (int y = 12; y < 18; y++)
            for (int x = 12; x < 18; x++)
                Assert.Equal(Color.FromArgb(0, 0, 0).ToArgb(), output.GetPixel(x, y).ToArgb());
    }
}

public class CaptureTests
{
    [Fact]
    public unsafe void Blank_frame_check_spots_all_black_but_not_a_real_screen()
    {
        int w = 200, h = 100;
        var pixels = new byte[w * h * 4];
        fixed (byte* p = pixels)
        {
            Assert.True(Capture.DxgiCapture.IsBlank(p, w * 4, 0, 0, w, h));
            // A dark-grey title bar is enough to count as a real image.
            for (int y = 10; y < 16; y++)
                for (int x = 0; x < w; x++) pixels[(y * w + x) * 4] = 30;
            Assert.False(Capture.DxgiCapture.IsBlank(p, w * 4, 0, 0, w, h));
            // The check only looks inside the given area.
            Assert.True(Capture.DxgiCapture.IsBlank(p, w * 4, 0, 50, w, 50));
        }
    }
}

public class ToolbarTests
{
    private static readonly Rectangle Monitor = new(0, 0, 1920, 1080);
    private static readonly Size Bar = new(600, 90);

    [Fact]
    public void Toolbar_sits_below_the_lower_right_corner_by_default()
    {
        var sel = new Rectangle(700, 200, 800, 400);
        var (left, top) = Toolbar.Place(sel, Monitor, Bar, 10, 4);
        Assert.Equal(sel.Right - Bar.Width, left);   // right edges line up
        Assert.Equal(sel.Bottom + 10, top);          // just below
    }

    [Fact]
    public void Toolbar_moves_to_the_lower_left_corner_when_right_aligning_runs_off_screen()
    {
        var sel = new Rectangle(20, 200, 300, 300);  // narrow, near the left edge
        var (left, top) = Toolbar.Place(sel, Monitor, Bar, 10, 4);
        Assert.Equal(sel.Left, left);
        Assert.Equal(sel.Bottom + 10, top);
    }

    [Fact]
    public void Toolbar_goes_inside_the_screenshot_when_there_is_no_room_below()
    {
        var sel = new Rectangle(500, 300, 1000, 780); // reaches the bottom of the monitor
        var (left, top) = Toolbar.Place(sel, Monitor, Bar, 10, 4);
        Assert.Equal(sel.Right - Bar.Width - 10, left);
        Assert.Equal(sel.Bottom - Bar.Height - 10, top);
        Assert.True(sel.Contains(new Rectangle(left, top, Bar.Width, Bar.Height)));
    }

    [Fact]
    public void Toolbar_inside_a_full_screen_capture_stays_on_the_monitor()
    {
        var (left, top) = Toolbar.Place(Monitor, Monitor, Bar, 10, 4);
        Assert.True(Monitor.Contains(new Rectangle(left, top, Bar.Width, Bar.Height)));
        Assert.Equal(Monitor.Right - Bar.Width - 10, left);   // bottom-right inside
    }

    [Fact]
    public void Toolbar_stays_on_the_selection_monitor()
    {
        using var toolbar = new Toolbar();
        var monitor = new Rectangle(0, 0, 1920, 1080);

        toolbar.Layout(new Rectangle(1800, 1000, 100, 70), monitor, 1.5f, ToolKind.Arrow);
        Assert.True(monitor.Contains(toolbar.Bounds));
        Assert.Equal(4, toolbar.Buttons.Count(b => b.Kind == Toolbar.Kind.Line));
        Assert.Equal(3, toolbar.Buttons.Count(b => b.Kind == Toolbar.Kind.Heads));

        toolbar.Layout(new Rectangle(0, 0, 1920, 1080), monitor, 1f, ToolKind.Pixelate);
        Assert.True(monitor.Contains(toolbar.Bounds));
        Assert.DoesNotContain(toolbar.Buttons, b => b.Kind is Toolbar.Kind.Line or Toolbar.Kind.Heads or Toolbar.Kind.HighlightMode);

        toolbar.Layout(new Rectangle(0, 0, 900, 500), monitor, 1f, ToolKind.Highlight);
        Assert.Equal(2, toolbar.Buttons.Count(b => b.Kind == Toolbar.Kind.HighlightMode));
        Assert.Equal(14, toolbar.Buttons.Count(b => b.Kind is Toolbar.Kind.Tool or Toolbar.Kind.Undo or Toolbar.Kind.Copy or Toolbar.Kind.Save or Toolbar.Kind.CopyText));
        Assert.Single(toolbar.Buttons, b => b.Kind == Toolbar.Kind.TimeStamp);
        Assert.Single(toolbar.Buttons, b => b.Kind == Toolbar.Kind.ColorPicker);
        Assert.DoesNotContain(toolbar.Buttons, b => b.Kind == Toolbar.Kind.Color);
    }

    [Fact]
    public void Colour_button_opens_a_ten_colour_popup_on_screen()
    {
        using var toolbar = new Toolbar { ColorPopupOpen = true };
        var monitor = new Rectangle(0, 0, 1920, 1080);
        toolbar.Layout(new Rectangle(100, 0, 600, 80), monitor, 1f, ToolKind.Rect);

        Assert.Equal(10, toolbar.Buttons.Count(b => b.Kind == Toolbar.Kind.Color));
        Assert.True(monitor.Contains(toolbar.PopupBounds));
        Assert.False(toolbar.PopupBounds.IntersectsWith(toolbar.Bounds));
        var swatch = toolbar.Buttons.First(b => b.Kind == Toolbar.Kind.Color && b.Index == 4);
        Assert.Same(swatch, toolbar.HitTest(new Point(swatch.Bounds.X + 5, swatch.Bounds.Y + 5)));
    }
}

public class ShapeStyleTests
{
    [Fact]
    public void Restyling_the_same_shape_repeatedly_is_one_undo_step()
    {
        using var doc = new AnnotationDocument();
        doc.Reset(new Rectangle(0, 0, 200, 200));
        var drawn = new RectAnnotation(new Rectangle(10, 10, 50, 50), new Stroke(Color.Red, 2, LineStyle.Solid));
        doc.Add(drawn);

        Annotation current = drawn;
        for (int w = 3; w <= 6; w++)
        {
            var next = ((IRestylable)current).Restyle(new Stroke(Color.Red, w, LineStyle.Dashed), ArrowHeads.End, ShapeKind.Ellipse);
            doc.Replace(current, next);
            current = next;
        }
        var final = Assert.IsType<RectAnnotation>(Assert.Single(doc.Items));
        Assert.Equal(6, final.Stroke.Width);
        Assert.Equal(LineStyle.Dashed, final.Stroke.Style);
        Assert.Equal(ShapeKind.Ellipse, final.Shape);

        Assert.True(doc.Undo());
        Assert.Same(drawn, Assert.Single(doc.Items));
        Assert.True(doc.Redo());
        Assert.Same(final, Assert.Single(doc.Items));
    }

    [Fact]
    public void Shape_dropdown_lists_all_shapes()
    {
        using var toolbar = new Toolbar { Popup = ToolbarPopup.Shape };
        var monitor = new Rectangle(0, 0, 1920, 1080);
        toolbar.Layout(new Rectangle(100, 300, 600, 300), monitor, 1f, ToolKind.Rect);
        Assert.Equal(Enum.GetValues<ShapeKind>().Length, toolbar.Buttons.Count(b => b.Kind == Toolbar.Kind.Shape));
        Assert.True(monitor.Contains(toolbar.PopupBounds));
    }

    [Theory]
    [InlineData(ShapeKind.Ellipse)]
    [InlineData(ShapeKind.Triangle)]
    [InlineData(ShapeKind.Diamond)]
    [InlineData(ShapeKind.Star)]
    public void Shapes_stay_inside_their_box(ShapeKind shape)
    {
        using var bmp = new Bitmap(120, 120);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
            new RectAnnotation(new Rectangle(20, 20, 80, 80), new Stroke(Color.Black, 2, LineStyle.Solid), shape).Render(g);
        }
        int inside = 0, outside = 0;
        for (int y = 0; y < 120; y++)
            for (int x = 0; x < 120; x++)
                if (bmp.GetPixel(x, y).R < 128)
                {
                    if (x >= 17 && x <= 103 && y >= 17 && y <= 103) inside++;
                    else outside++;
                }
        Assert.True(inside > 100);
        Assert.Equal(0, outside);
    }

    [Fact]
    public void Text_highlight_fills_only_its_bands()
    {
        using var bmp = new Bitmap(100, 60);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
            new TextHighlightAnnotation(new[] { new Rectangle(10, 10, 50, 12), new Rectangle(10, 30, 30, 12) }, Color.FromArgb(255, 185, 0)).Render(g);
        }
        Assert.True(bmp.GetPixel(30, 15).B < 200);   // yellow-ish inside the first band
        Assert.True(bmp.GetPixel(20, 35).B < 200);   // second band
        Assert.Equal(255, bmp.GetPixel(55, 35).B);   // right of the shorter second band stays white
    }

    [Fact]
    public void Highlighter_uses_the_chosen_colour_see_through()
    {
        using var bmp = new Bitmap(60, 40);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
            var green = new TextHighlightAnnotation(new[] { new Rectangle(5, 5, 20, 20) }, Color.FromArgb(16, 160, 16));
            ((IRestylable)green).Restyle(new Stroke(Color.FromArgb(0, 120, 212), 4, LineStyle.Solid), ArrowHeads.End, ShapeKind.Rectangle).Render(g);
            new StrokeAnnotation(new[] { new Point(40, 15), new Point(50, 15) }, Color.FromArgb(232, 17, 35), 4, highlighter: true).Render(g);
        }
        var blue = bmp.GetPixel(15, 15);
        Assert.True(blue.B > blue.R + 40 && blue.R > 60);   // restyled to blue, and white shows through
        var red = bmp.GetPixel(45, 15);
        Assert.True(red.R > red.B + 40 && red.B > 60);       // freehand highlighter in red, see-through
    }

    [Fact]
    public void Dashed_line_leaves_gaps_and_both_heads_are_drawn()
    {
        using var bmp = new Bitmap(220, 60);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
            new ArrowAnnotation(new Point(10, 30), new Point(210, 30), new Stroke(Color.Black, 4, LineStyle.Dashed), ArrowHeads.Both).Render(g);
        }
        int dark = 0;
        for (int x = 40; x < 180; x++) if (bmp.GetPixel(x, 30).R < 128) dark++;
        Assert.InRange(dark, 40, 120);              // dashes, not a solid run of 140
        Assert.True(bmp.GetPixel(14, 30).R < 128);   // tip at the start
        Assert.True(bmp.GetPixel(206, 30).R < 128);  // tip at the end
    }
}

public class TextTests
{
    [Fact]
    public void Text_joins_words_with_spaces_and_lines_with_breaks()
    {
        var page = new OcrPage(new[]
        {
            new OcrWord("Hello", new Rectangle(0, 0, 10, 10), 0),
            new OcrWord("world", new Rectangle(12, 0, 10, 10), 0),
            new OcrWord("again", new Rectangle(0, 20, 10, 10), 1),
        }, useSpaces: true);
        Assert.Equal("Hello world" + Environment.NewLine + "again", page.TextOf(new[] { 2, 0, 1 }));
        Assert.Equal("world", page.TextOf(new[] { 1 }));
    }

    [Fact]
    public void AddRange_is_one_undo_step()
    {
        using var source = new Bitmap(50, 50);
        using var doc = new AnnotationDocument();
        doc.Reset(new Rectangle(0, 0, 50, 50));
        doc.AddRange(new Annotation[]
        {
            new RedactionAnnotation(RedactionKind.Box, new Rectangle(0, 0, 10, 5), source, 0),
            new RedactionAnnotation(RedactionKind.Box, new Rectangle(0, 10, 10, 5), source, 0),
        });
        Assert.Equal(2, doc.Items.Count);
        doc.Undo();
        Assert.True(doc.IsEmpty);
    }

    [Fact]
    public async Task Ocr_reads_rendered_text_and_maps_it_back_to_frame_coordinates()
    {
        if (!OcrService.IsAvailable) return; // no OCR language pack on this machine
        using var image = new Bitmap(900, 300, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(image))
        {
            g.Clear(Color.White);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            using var font = new Font("Segoe UI", 15f, GraphicsUnit.Pixel);
            g.DrawString("Invoice sent to jane.doe@example.com", font, Brushes.Black, 420, 200);
        }

        var snapshots = OcrService.Snapshot(image, new[] { new Rectangle(400, 150, 500, 150) });
        var page = await OcrService.RecognizeAsync(snapshots, 2f);

        var invoice = Assert.Single(page.Words, w => w.Text == "Invoice");
        Assert.InRange(invoice.Bounds.X, 415, 430);
        Assert.InRange(invoice.Bounds.Y, 195, 215);
        Assert.Contains(page.Words, w => w.Text.Contains("jane.doe@example.com"));
    }
}
