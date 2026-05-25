using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using AvUtil;
using PurplePen;
using PurplePen.MapModel;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;

namespace AvPurplePen
{
    // Class that draws the highlights from the map viewer as an IAvaloniaDrawing, for later display
    // by a PanAndZoom control.
    public class HighlightDrawing : IAvaloniaDrawing
    {
        private const short HighlightColorBaseOcadId = 720;

        IMapViewerHighlight[] highlights = new IMapViewerHighlight[0];
        IMapViewerHighlight[] legacyHighlights = new IMapViewerHighlight[0];
        Map? highlightMap;

        public Rect Bounds {
            get {
                Rect bounds = new Rect(0, 0, 0, 0);
                foreach (var highlight in highlights) {
                    RectangleF highlightBounds = highlight.GetHighlightBounds();
                    bounds = bounds.Union(Conv.ToAvRect(highlightBounds));
                }
                return bounds;
            }
        }

        public event EventHandler? DrawingChanged;

        // Draw all the highlights on an Avalonia DrawingContext. Because we are using Skia, we need to create
        // a writable bitmap and use Skia to draw to that. This is not ideal from a performance perspective, but
        // should be OK. We can optimize later by reducing the size of the bitmap to just one big enough for the 
        // bounds of the highlights.
        public void Draw(DrawingContext drawingContext, Rect rectToDraw, PixelSize pixelSize, Matrix transformWorldToPixel)
        {
            if (highlights.Length == 0)
                return;

            RectangleF sourceRect = new RectangleF((float)rectToDraw.Left, (float)rectToDraw.Top, (float)rectToDraw.Width, (float)rectToDraw.Height);
            RectangleF destRect = new RectangleF(0, 0, pixelSize.Width, pixelSize.Height);
            PurplePen.Graphics2D.Matrix xformWorldToPixel = PurplePen.Graphics2D.Geometry.CreateRectangleTransform(sourceRect, destRect);

            // Get the bounds of all the highlights, slightly expanded.
            Rect highlightBounds = Bounds;
            if (highlightBounds.Width == 0 || highlightBounds.Height == 0)
                return;

            // Inflate by 2 pixels on each side, in case of rounding errors and the like.
            // Make sure no bigger than rectToDraw.
            float inflationAmount = PurplePen.Graphics2D.Geometry.TransformDistance(2F, xformWorldToPixel);
            highlightBounds.Inflate(inflationAmount);
            highlightBounds = highlightBounds.Intersect(rectToDraw);

            // For now, create a writable bitmap of the full window size. But we should be able to instead create one
            // that is just big enough for "highlightBounds" of the highlights, and draw that, which would be more efficient.

            WriteableBitmapTracker skiaBitmap = SkiaWriteableBitmapUtil.DrawToBitmap(pixelSize, canvas => {
                canvas.Clear(SKColors.Transparent);

                using (Skia_GraphicsTarget grTarget = new Skia_GraphicsTarget(canvas)) {
                    // Old Purple Pen was not anti-aliased, but unless it's a performance issue it's nicer to
                    // turn it on. I turn it off specifically for the cross-hair drawing to get that crisp.
                    grTarget.PushAntiAliasing(true);

                    try {
                        Map? map = highlightMap;
                        if (map != null) {
                            PurplePen.MapModel.RenderOptions renderOptions = new PurplePen.MapModel.RenderOptions();
                            renderOptions.minResolution = Math.Min(sourceRect.Width / pixelSize.Width, sourceRect.Height / pixelSize.Height);
                            renderOptions.renderTemplates = RenderTemplateOption.MapOnly;
                            renderOptions.blendOverprintedColors = true;

                            grTarget.PushTransform(xformWorldToPixel);
                            try {
                                using (map.Read()) {
                                    map.Draw(grTarget, sourceRect, renderOptions, null);
                                }
                            }
                            finally {
                                grTarget.PopTransform();
                            }
                        }

                        // This graphics target is set up with pixel coordinates, which is what we want.
                        foreach (IMapViewerHighlight highlight in legacyHighlights) {
                            highlight.DrawHighlight(grTarget, xformWorldToPixel);
                        }
                    }
                    finally {
                        grTarget.PopAntiAliasing();
                    }
                }
            });

            try {
                // The highlight bitmap is drawn for the same world rectangle as the map
                // cache, so the active map transform rotates/scales both layers together.
                drawingContext.DrawImage(skiaBitmap.Bitmap, rectToDraw);
            }
            finally {
                skiaBitmap.Dispose();
            }
        }

        public void SetHighlights(IMapViewerHighlight[]? newHighlights)
        {
            if (newHighlights == null)
                newHighlights = new IMapViewerHighlight[0];

            if (highlights.Length == 0 && newHighlights.Length == 0)
                return;

            Map? newHighlightMap = BuildHighlightMap(newHighlights, out IMapViewerHighlight[] newLegacyHighlights);
            Map? oldHighlightMap = highlightMap;

            highlights = newHighlights;
            legacyHighlights = newLegacyHighlights;
            highlightMap = newHighlightMap;
            oldHighlightMap?.Dispose();
            DrawingChanged?.Invoke(this, EventArgs.Empty);
        }

        // Build a temporary map from selected course objects so selection highlighting uses
        // the normal course vector rendering path instead of bespoke overlay drawing.
        private static Map? BuildHighlightMap(IMapViewerHighlight[] newHighlights, out IMapViewerHighlight[] newLegacyHighlights)
        {
            CourseLayout highlightLayout = new CourseLayout();
            List<IMapViewerHighlight> legacyHighlightList = new List<IMapViewerHighlight>();
            int courseObjectCount = 0;

            SetHighlightLayerColors(highlightLayout);

            foreach (IMapViewerHighlight highlight in newHighlights) {
                CourseObj? courseObject = highlight as CourseObj;
                if (courseObject != null && ShouldRenderAsCourseObject(courseObject)) {
                    CourseObj courseObjectClone = (CourseObj)courseObject.Clone();
                    highlightLayout.AddCourseObject(courseObjectClone);
                    ++courseObjectCount;
                }
                else {
                    legacyHighlightList.Add(highlight);
                }
            }

            newLegacyHighlights = legacyHighlightList.ToArray();

            if (courseObjectCount == 0)
                return null;

            CourseLayout.MapRenderOptions mapRenderOptions = new CourseLayout.MapRenderOptions();
            return highlightLayout.RenderToMap(mapRenderOptions);
        }

        // Use the selection highlight color for every course layer in the temporary layout.
        private static void SetHighlightLayerColors(CourseLayout highlightLayout)
        {
            PurplePen.Graphics2D.CmykColor highlightColor = PurplePen.Graphics2D.CmykColor.FromColor(NormalCourseAppearance.highlightColor);

            for (int layerIndex = 0; layerIndex < CourseLayout.LAYERCOUNT; ++layerIndex) {
                CourseLayer layer = (CourseLayer)layerIndex;
                short upperOcadId = (short)(HighlightColorBaseOcadId + layerIndex * 2);
                short lowerOcadId = (short)(HighlightColorBaseOcadId + layerIndex * 2 + 1);
                string colorName = "Selection highlight " + layer.ToString();

                highlightLayout.SetLayerColor(layer, upperOcadId, colorName,
                                               highlightColor.Cyan, highlightColor.Magenta, highlightColor.Yellow, highlightColor.Black, false);
                highlightLayout.SetLowerLayerColor(layer, lowerOcadId, colorName + " lower",
                                                    highlightColor.Cyan, highlightColor.Magenta, highlightColor.Yellow, highlightColor.Black, false);
            }
        }

        // Course objects with edit handles still need the legacy path so the handles are visible.
        private static bool ShouldRenderAsCourseObject(CourseObj courseObject)
        {
            PointF[] handles = courseObject.GetHandles();
            return handles == null || handles.Length == 0;
        }
    }
}
