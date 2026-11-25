using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Dn42Daemon.Frontend.ViewModels;

namespace Dn42Daemon.Frontend.Views
{
    /// <summary>
    /// View that displays fleet.
    /// </summary>
    public partial class FleetView : UserControl
    {
        /// <summary>
        /// Backing field that stores the resize Column.
        /// </summary>
        private NodeListColumnViewModel? _resizeColumn;
        /// <summary>
        /// Backing field that stores the resizing Name Column.
        /// </summary>
        private bool _resizingNameColumn;
        /// <summary>
        /// Backing field that stores the resize Start X.
        /// </summary>
        private double _resizeStartX;
        /// <summary>
        /// Backing field that stores the resize Start Width.
        /// </summary>
        private double _resizeStartWidth;

        /// <summary>
        /// Initializes a new instance of the FleetView class.
        /// </summary>
        public FleetView()
        {
            InitializeComponent();
            SizeChanged += OnSizeChanged;
            NodeTableBodyScroll.ScrollChanged += OnTableBodyScrollChanged;
        }

        /// <summary>
        /// Gets or sets the view Model.
        /// </summary>
        private FleetViewModel? ViewModel => DataContext as FleetViewModel;

        /// <summary>
        /// Feeds the viewport width to the view model so it can decide whether the identity panel fits.
        /// The node table itself never shrinks below <c>TableContentWidth</c>; it scrolls instead.
        /// </summary>
        private void OnSizeChanged(object? sender, SizeChangedEventArgs e)
        {
            ViewModel?.UpdateViewport(e.NewSize.Width);
        }

        /// <summary>Keeps the sticky header aligned with the horizontally scrolled rows.</summary>
        private void OnTableBodyScrollChanged(object? sender, ScrollChangedEventArgs e)
        {
            NodeTableHeaderScroll.Offset = new Vector(NodeTableBodyScroll.Offset.X, 0);
        }

        /// <summary>
        /// Handles the name Column Resize Pressed event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
        private void OnNameColumnResizePressed(object? sender, PointerPressedEventArgs e)
        {
            if (ViewModel is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                return;
            }

            BeginResize(e, ViewModel.NameColumnWidth, column: null);
        }

        /// <summary>
        /// Handles the column Resize Pressed event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
        private void OnColumnResizePressed(object? sender, PointerPressedEventArgs e)
        {
            if (sender is not Control control ||
                control.DataContext is not NodeListColumnViewModel column ||
                !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                return;
            }

            BeginResize(e, column.Width, column);
        }

        /// <summary>
        /// Performs begin Resize.
        /// </summary>
        /// <param name="e">The event arguments.</param>
        /// <param name="startWidth">The start Width.</param>
        /// <param name="column">The optional column.</param>
        private void BeginResize(PointerPressedEventArgs e, double startWidth, NodeListColumnViewModel? column)
        {
            _resizeColumn = column;
            _resizingNameColumn = column is null;
            _resizeStartX = e.GetPosition(this).X;
            _resizeStartWidth = startWidth;
            if (e.Source is IInputElement source)
            {
                e.Pointer.Capture(source);
            }

            e.Handled = true;
        }

        /// <summary>
        /// Handles the column Resize Moved event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
        private void OnColumnResizeMoved(object? sender, PointerEventArgs e)
        {
            if (_resizeColumn is null && !_resizingNameColumn)
            {
                return;
            }

            var width = _resizeStartWidth + (e.GetPosition(this).X - _resizeStartX);
            if (_resizingNameColumn)
            {
                ViewModel?.SetNameColumnWidth(width);
            }
            else
            {
                _resizeColumn?.SetWidth(width);
            }

            e.Handled = true;
        }

        /// <summary>
        /// Handles the column Resize Released event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
        private void OnColumnResizeReleased(object? sender, PointerReleasedEventArgs e)
        {
            if (_resizeColumn is null && !_resizingNameColumn)
            {
                return;
            }

            _resizeColumn = null;
            _resizingNameColumn = false;
            e.Pointer.Capture(null);
            ViewModel?.PersistColumnLayout();
            e.Handled = true;
        }
    }
}
