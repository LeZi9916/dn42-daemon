using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Dn42Daemon.Frontend.ViewModels;

namespace Dn42Daemon.Frontend.Views
{
    public partial class FleetView : UserControl
    {
        private NodeListColumnViewModel? _resizeColumn;
        private bool _resizingNameColumn;
        private double _resizeStartX;
        private double _resizeStartWidth;

        public FleetView()
        {
            InitializeComponent();
            SizeChanged += OnSizeChanged;
            NodeTableBodyScroll.ScrollChanged += OnTableBodyScrollChanged;
        }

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

        private void OnNameColumnResizePressed(object? sender, PointerPressedEventArgs e)
        {
            if (ViewModel is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                return;
            }

            BeginResize(e, ViewModel.NameColumnWidth, column: null);
        }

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
