using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;

using Bloxstrap.UI.ViewModels.Overlay;

using SymbolRegular = Wpf.Ui.Common.SymbolRegular;

namespace Bloxstrap.UI.Elements.Overlay
{
    /// <summary>
    /// A window inside the overlay, as opposed to a window of its own: placed on a <see cref="Canvas"/>, moved by
    /// dragging its header and resized by dragging any of its edges or corners, like a window in Windows.
    /// </summary>
    /// <remarks>
    /// The template supplies the parts it supports, all <see cref="Thumb"/>s: <c>PART_Move</c> to drag it around,
    /// and <c>PART_Left</c>, <c>PART_Top</c>, <c>PART_Right</c>, <c>PART_Bottom</c>, <c>PART_TopLeft</c>,
    /// <c>PART_TopRight</c>, <c>PART_BottomLeft</c> and <c>PART_BottomRight</c> to resize it.
    /// </remarks>
    [TemplatePart(Name = "PART_Move", Type = typeof(Thumb))]
    [TemplatePart(Name = "PART_Left", Type = typeof(Thumb))]
    [TemplatePart(Name = "PART_Top", Type = typeof(Thumb))]
    [TemplatePart(Name = "PART_Right", Type = typeof(Thumb))]
    [TemplatePart(Name = "PART_Bottom", Type = typeof(Thumb))]
    [TemplatePart(Name = "PART_TopLeft", Type = typeof(Thumb))]
    [TemplatePart(Name = "PART_TopRight", Type = typeof(Thumb))]
    [TemplatePart(Name = "PART_BottomLeft", Type = typeof(Thumb))]
    [TemplatePart(Name = "PART_BottomRight", Type = typeof(Thumb))]
    public class OverlayPanel : ContentControl
    {
        [Flags]
        private enum Edges
        {
            None = 0,
            Left = 1,
            Top = 2,
            Right = 4,
            Bottom = 8
        }

        private static readonly (string Part, Edges Edges)[] Parts =
        {
            ("PART_Move", Edges.None),
            ("PART_Left", Edges.Left),
            ("PART_Top", Edges.Top),
            ("PART_Right", Edges.Right),
            ("PART_Bottom", Edges.Bottom),
            ("PART_TopLeft", Edges.Top | Edges.Left),
            ("PART_TopRight", Edges.Top | Edges.Right),
            ("PART_BottomLeft", Edges.Bottom | Edges.Left),
            ("PART_BottomRight", Edges.Bottom | Edges.Right)
        };

        private readonly List<Thumb> _thumbs = new();

        // where the mouse and the frame were when the drag started, in the container's coordinates
        private Point _dragStart;
        private Rect _frameAtDragStart;

        public static readonly DependencyProperty FrameProperty = DependencyProperty.Register(
            nameof(Frame), typeof(IOverlayFrame), typeof(OverlayPanel), new PropertyMetadata(null, OnFrameChanged));

        public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
            nameof(Title), typeof(string), typeof(OverlayPanel), new PropertyMetadata(string.Empty));

        public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
            nameof(Icon), typeof(SymbolRegular), typeof(OverlayPanel), new PropertyMetadata(SymbolRegular.Empty));

        public static readonly DependencyProperty CanResizeProperty = DependencyProperty.Register(
            nameof(CanResize), typeof(bool), typeof(OverlayPanel), new PropertyMetadata(true));

        public static readonly DependencyProperty CanMoveProperty = DependencyProperty.Register(
            nameof(CanMove), typeof(bool), typeof(OverlayPanel), new PropertyMetadata(true));

        /// <summary>
        /// Where the panel is and how big it is
        /// </summary>
        public IOverlayFrame? Frame
        {
            get => (IOverlayFrame?)GetValue(FrameProperty);
            set => SetValue(FrameProperty, value);
        }

        public string Title
        {
            get => (string)GetValue(TitleProperty);
            set => SetValue(TitleProperty, value);
        }

        public SymbolRegular Icon
        {
            get => (SymbolRegular)GetValue(IconProperty);
            set => SetValue(IconProperty, value);
        }

        public bool CanResize
        {
            get => (bool)GetValue(CanResizeProperty);
            set => SetValue(CanResizeProperty, value);
        }

        public bool CanMove
        {
            get => (bool)GetValue(CanMoveProperty);
            set => SetValue(CanMoveProperty, value);
        }

        /// <summary>
        /// Raised when the panel is clicked anywhere, or starts being dragged, so that it can be brought to the front
        /// </summary>
        public event EventHandler? Pressed;

        /// <summary>
        /// Raised as the panel is being moved or resized, which is a lot
        /// </summary>
        public event EventHandler? FrameChanging;

        private static void OnFrameChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var panel = (OverlayPanel)d;

            if (e.NewValue is not IOverlayFrame frame)
                return;

            panel.SetBinding(Canvas.LeftProperty, new Binding(nameof(IOverlayFrame.X)) { Source = frame, Mode = BindingMode.OneWay });
            panel.SetBinding(Canvas.TopProperty, new Binding(nameof(IOverlayFrame.Y)) { Source = frame, Mode = BindingMode.OneWay });
            panel.SetBinding(WidthProperty, new Binding(nameof(IOverlayFrame.Width)) { Source = frame, Mode = BindingMode.OneWay });
            panel.SetBinding(HeightProperty, new Binding(nameof(IOverlayFrame.Height)) { Source = frame, Mode = BindingMode.OneWay });
        }

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();

            foreach (Thumb thumb in _thumbs)
            {
                thumb.DragStarted -= Thumb_DragStarted;
                thumb.DragDelta -= Thumb_DragDelta;
                thumb.DragCompleted -= Thumb_DragCompleted;
            }

            _thumbs.Clear();

            foreach ((string part, Edges edges) in Parts)
            {
                if (GetTemplateChild(part) is not Thumb thumb)
                    continue;

                thumb.Tag = edges;
                thumb.DragStarted += Thumb_DragStarted;
                thumb.DragDelta += Thumb_DragDelta;
                thumb.DragCompleted += Thumb_DragCompleted;

                _thumbs.Add(thumb);
            }
        }

        protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
        {
            base.OnPreviewMouseDown(e);

            Pressed?.Invoke(this, EventArgs.Empty);
        }

        private void Thumb_DragStarted(object sender, DragStartedEventArgs e)
        {
            if (Frame is IOverlayFrame frame && Parent is IInputElement container)
            {
                _dragStart = Mouse.GetPosition(container);
                _frameAtDragStart = new Rect(frame.X, frame.Y, frame.Width, frame.Height);
            }

            Pressed?.Invoke(this, EventArgs.Empty);
        }

        private void Thumb_DragCompleted(object sender, DragCompletedEventArgs e) => Frame?.Commit();

        /// <remarks>
        /// The thumb's own report of how far it has been dragged isn't used: it's measured from where the thumb is now,
        /// and a thumb on an edge moves with the edge. When the mouse moves faster than the overlay is laid out again,
        /// that's measured from a stale place and the window runs ahead of the mouse. Instead, the window is put where
        /// it was when the drag started, plus how far the mouse has gone since, measured on the container, which doesn't move.
        /// </remarks>
        private void Thumb_DragDelta(object sender, DragDeltaEventArgs e)
        {
            if (Frame is not IOverlayFrame frame || sender is not Thumb { Tag: Edges edges } || Parent is not FrameworkElement container)
                return;

            // the panel has to stay within whatever it's on
            var bounds = new Size(container.ActualWidth, container.ActualHeight);

            Point mouse = Mouse.GetPosition(container);
            double dx = mouse.X - _dragStart.X;
            double dy = mouse.Y - _dragStart.Y;

            double x = _frameAtDragStart.X;
            double y = _frameAtDragStart.Y;
            double width = _frameAtDragStart.Width;
            double height = _frameAtDragStart.Height;

            double minWidth = Math.Min(frame.MinWidth, bounds.Width);
            double minHeight = Math.Min(frame.MinHeight, bounds.Height);

            if (edges == Edges.None)
            {
                if (!CanMove)
                    return;

                x = Math.Clamp(x + dx, 0, Math.Max(bounds.Width - width, 0));
                y = Math.Clamp(y + dy, 0, Math.Max(bounds.Height - height, 0));
            }
            else
            {
                if (!CanResize)
                    return;

                if (edges.HasFlag(Edges.Left))
                {
                    double right = x + width;

                    x = Math.Clamp(x + dx, 0, right - minWidth);
                    width = right - x;
                }
                else if (edges.HasFlag(Edges.Right))
                {
                    width = Math.Clamp(width + dx, minWidth, Math.Max(bounds.Width - x, minWidth));
                }

                if (edges.HasFlag(Edges.Top))
                {
                    double bottom = y + height;

                    y = Math.Clamp(y + dy, 0, bottom - minHeight);
                    height = bottom - y;
                }
                else if (edges.HasFlag(Edges.Bottom))
                {
                    height = Math.Clamp(height + dy, minHeight, Math.Max(bounds.Height - y, minHeight));
                }
            }

            // only what changed, as each change has the window laid out again
            if (x != frame.X)
                frame.X = x;

            if (y != frame.Y)
                frame.Y = y;

            if (width != frame.Width)
                frame.Width = width;

            if (height != frame.Height)
                frame.Height = height;

            FrameChanging?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Pulls the panel back within a container that has shrunk, shrinking it too if it no longer fits
        /// </summary>
        public static void KeepWithin(IOverlayFrame frame, Size bounds)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0)
                return;

            double width = Math.Clamp(frame.Width, Math.Min(frame.MinWidth, bounds.Width), bounds.Width);
            double height = Math.Clamp(frame.Height, Math.Min(frame.MinHeight, bounds.Height), bounds.Height);
            double x = Math.Clamp(frame.X, 0, bounds.Width - width);
            double y = Math.Clamp(frame.Y, 0, bounds.Height - height);

            if (width != frame.Width)
                frame.Width = width;

            if (height != frame.Height)
                frame.Height = height;

            if (x != frame.X)
                frame.X = x;

            if (y != frame.Y)
                frame.Y = y;
        }
    }
}
