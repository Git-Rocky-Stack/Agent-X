using System.ComponentModel;
using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using AgentX.Core.Services.Intelligence.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.System;

namespace AgentX.App.Views;

/// <summary>
/// The Knowledge Graph page. Draws the graph its view model describes on a canvas inside a scroll
/// viewer: a closer view is a larger drawing, moved by dragging or with the scroll bars.
/// </summary>
public sealed partial class KnowledgeGraphPage : Page
{
    private const double DrawingMargin = 40;

    /// <summary>A pane smaller than this has not been laid out yet.</summary>
    private const double SmallestPane = 50;

    private const double LabelWidth = 128;
    private const double Dimmed = 0.12;
    private const double PickedRingGap = 6;

    /// <summary>How far the pointer moves before a press on the glass is a drag and not a click.</summary>
    private const double DragDistance = 4;

    private double _drawnZoom = KnowledgeGraphViewModel.WholeGraph;
    private Point? _zoomAnchor;
    private (Point From, double Left, double Top)? _drag;
    private bool _hasDragged;

    public KnowledgeGraphViewModel ViewModel { get; }

    public KnowledgeGraphPage()
    {
        ViewModel = App.GetService<KnowledgeGraphViewModel>();
        InitializeComponent();

        Loaded += OnPageLoaded;
        Unloaded += OnPageUnloaded;
    }

    private async void OnPageLoaded(object sender, RoutedEventArgs e)
    {
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        await ViewModel.InitializeAsync();
    }

    private void OnPageUnloaded(object sender, RoutedEventArgs e)
    {
        // Pairs the subscription made on Loaded, and stops a layout still running for this page
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.CancelBuild();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(KnowledgeGraphViewModel.ZoomLevel):
                ApplyZoom();
                break;

            // A build that brings a new picked item, new matches and a new graph is drawn once
            case nameof(KnowledgeGraphViewModel.GraphData):
            case nameof(KnowledgeGraphViewModel.LitNodeIds):
            case nameof(KnowledgeGraphViewModel.ShowDocuments):
            case nameof(KnowledgeGraphViewModel.ShowCollections):
            case nameof(KnowledgeGraphViewModel.ShowTags):
                RequestDrawing();
                break;

            case nameof(KnowledgeGraphViewModel.SelectedNode):
                ListScroller.ChangeView(null, 0, null, disableAnimation: true);
                BringSelectedIntoView();
                break;
        }
    }

    // -- Keys and rows ---------------------------------------------------

    private void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            ViewModel.SelectFirstMatchCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnRowClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: GraphNode node })
        {
            ViewModel.SelectNodeCommand.Execute(node);

            // The row is gone with its list; stay on this plate
            CloseKey.Focus(FocusState.Programmatic);
        }
    }

    /// <summary>The key goes away with the picked item, so the focus moves on before it does.</summary>
    private void OnCloseClick(object sender, RoutedEventArgs e) => SearchField.Focus(FocusState.Programmatic);

    private void OnOpenVaultClick(object sender, RoutedEventArgs e) => OpenVault(documentId: null);

    private void OnOpenInVaultClick(object sender, RoutedEventArgs e) => OpenVault(ViewModel.SelectedNode?.EntityId);

    private static void OpenVault(long? documentId)
    {
        if (App.MainWindow is MainWindow mainWindow)
        {
            mainWindow.NavigateToPage("KnowledgeVault", documentId);
        }
    }

    // -- The size of the drawing -----------------------------------------

    private void OnGlassSizeChanged(object sender, SizeChangedEventArgs e) => SizeDrawing();

    private void OnDrawingSizeChanged(object sender, SizeChangedEventArgs e) => RequestDrawing();

    private void SizeDrawing()
    {
        GraphCanvas.Width = GraphScroller.ActualWidth * ViewModel.ZoomLevel;
        GraphCanvas.Height = GraphScroller.ActualHeight * ViewModel.ZoomLevel;
    }

    /// <summary>Resizes the drawing and keeps the spot under the pointer, or else the middle, where it is.</summary>
    private void ApplyZoom()
    {
        var anchor = _zoomAnchor ?? new Point(GraphScroller.ActualWidth / 2, GraphScroller.ActualHeight / 2);
        var growth = ViewModel.ZoomLevel / _drawnZoom;
        var left = ((GraphScroller.HorizontalOffset + anchor.X) * growth) - anchor.X;
        var top = ((GraphScroller.VerticalOffset + anchor.Y) * growth) - anchor.Y;

        _drawnZoom = ViewModel.ZoomLevel;
        SizeDrawing();
        GraphScroller.UpdateLayout();
        GraphScroller.ChangeView(left, top, null, disableAnimation: true);
    }

    /// <summary>In a closer view an item picked from the list can stand outside the glass.</summary>
    private void BringSelectedIntoView()
    {
        if (ViewModel.SelectedNode is not { } node || ViewModel.ZoomLevel <= KnowledgeGraphViewModel.WholeGraph)
        {
            return;
        }

        var (x, y) = PlacesOf(ShownNodes()).Place(node, ViewModel.ZoomLevel);
        var (left, top) = (GraphScroller.HorizontalOffset, GraphScroller.VerticalOffset);
        var isInView = x > left && x < left + GraphScroller.ActualWidth && y > top && y < top + GraphScroller.ActualHeight;
        if (!isInView)
        {
            GraphScroller.ChangeView(x - (GraphScroller.ActualWidth / 2), y - (GraphScroller.ActualHeight / 2), null);
        }
    }

    // -- The pointer on the glass ----------------------------------------

    private void OnGlassPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(GraphScroller);
        if (point.Properties.IsLeftButtonPressed && GraphCanvas.CapturePointer(e.Pointer))
        {
            _drag = (point.Position, GraphScroller.HorizontalOffset, GraphScroller.VerticalOffset);
            _hasDragged = false;
        }
    }

    private void OnGlassMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_drag is not { } drag)
        {
            return;
        }

        var position = e.GetCurrentPoint(GraphScroller).Position;
        var (x, y) = (position.X - drag.From.X, position.Y - drag.From.Y);
        _hasDragged |= Math.Abs(x) > DragDistance || Math.Abs(y) > DragDistance;
        if (_hasDragged)
        {
            GraphScroller.ChangeView(drag.Left - x, drag.Top - y, null, disableAnimation: true);
        }
    }

    private void OnGlassReleased(object sender, PointerRoutedEventArgs e)
    {
        var isClick = _drag is not null && !_hasDragged;
        GraphCanvas.ReleasePointerCapture(e.Pointer);
        if (isClick)
        {
            ViewModel.ClearSelectionCommand.Execute(null);
        }
    }

    private void OnGlassLetGo(object sender, PointerRoutedEventArgs e) => _drag = null;

    private void OnGlassWheel(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(GraphScroller);
        var command = point.Properties.MouseWheelDelta > 0 ? ViewModel.ZoomInCommand : ViewModel.ZoomOutCommand;
        if (command.CanExecute(null))
        {
            _zoomAnchor = point.Position;
            command.Execute(null);
            _zoomAnchor = null;
        }

        e.Handled = true;
    }

    private void OnNodePressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Ellipse { Tag: GraphNode node })
        {
            HideTooltip();
            ViewModel.SelectNodeCommand.Execute(node);
            e.Handled = true;
        }
    }

    private void OnNodeEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Ellipse { Tag: GraphNode node })
        {
            TooltipName.Text = node.Label;
            TooltipDetail.Text = ViewModel.CaptionOf(node);

            // Beside the pointer, and on its other side near the right or bottom edge of the glass
            var point = e.GetCurrentPoint(GraphScroller).Position;
            NodeTooltip.Visibility = Visibility.Visible;
            NodeTooltip.Margin = default;
            NodeTooltip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var size = NodeTooltip.DesiredSize;
            var x = point.X + 16 + size.Width > GraphScroller.ActualWidth ? point.X - 16 - size.Width : point.X + 16;
            var y = Math.Min(point.Y, GraphScroller.ActualHeight - size.Height);
            NodeTooltip.Margin = new Thickness(Math.Max(x, 0), Math.Max(y, 0), 0, 0);
        }
    }

    private void OnNodeExited(object sender, PointerRoutedEventArgs e) => HideTooltip();

    private void HideTooltip() => NodeTooltip.Visibility = Visibility.Collapsed;

    // -- The drawing -----------------------------------------------------

    private bool _isDrawingRequested;

    /// <summary>Draws once after everything that changed in this turn.</summary>
    private void RequestDrawing()
    {
        if (_isDrawingRequested)
        {
            return;
        }

        _isDrawingRequested = DispatcherQueue.TryEnqueue(() =>
        {
            _isDrawingRequested = false;
            Draw();
        });
    }

    private void Draw()
    {
        GraphCanvas.Children.Clear();
        HideTooltip();

        var nodes = ShownNodes();
        if (nodes.Count == 0 || GraphScroller.ActualWidth < SmallestPane || GraphScroller.ActualHeight < SmallestPane)
        {
            return;
        }

        var places = PlacesOf(nodes);
        DrawLines(nodes.ToDictionary(node => node.Id), places);
        DrawCircles(nodes, places);
        DrawNames(nodes, places);
    }

    private List<GraphNode> ShownNodes() =>
        ViewModel.GraphData?.Nodes.Where(node => node.NodeType switch
        {
            GraphNodeType.Document => ViewModel.ShowDocuments,
            GraphNodeType.Collection => ViewModel.ShowCollections,
            _ => ViewModel.ShowTags,
        }).ToList() ?? [];

    private GraphPlaces PlacesOf(IReadOnlyList<GraphNode> nodes) =>
        GraphPlaces.For(nodes, GraphScroller.ActualWidth, GraphScroller.ActualHeight, DrawingMargin);

    private void DrawLines(Dictionary<string, GraphNode> nodes, GraphPlaces places)
    {
        foreach (var edge in ViewModel.GraphData!.Edges)
        {
            if (!nodes.TryGetValue(edge.SourceId, out var source) || !nodes.TryGetValue(edge.TargetId, out var target))
            {
                continue;
            }

            var isLit = IsLit(edge);
            var (x1, y1) = places.Place(source, ViewModel.ZoomLevel);
            var (x2, y2) = places.Place(target, ViewModel.ZoomLevel);
            GraphCanvas.Children.Add(new Line
            {
                X1 = x1,
                Y1 = y1,
                X2 = x2,
                Y2 = y2,
                Stroke = LineBrush(target),
                StrokeThickness = Math.Clamp(edge.Weight * (isLit == true ? 1.2 : 0.8), 0.5, 4),
                Opacity = isLit switch { true => 0.7, false => 0.06, null => 0.3 },
                IsHitTestVisible = false,
            });
        }
    }

    /// <summary>Whether a line belongs to what is lit; null while nothing is.</summary>
    private bool? IsLit(GraphEdge edge)
    {
        if (ViewModel.SelectedNode is { } selected)
        {
            return edge.SourceId == selected.Id || edge.TargetId == selected.Id;
        }

        return ViewModel.LitNodeIds is { } lit ? lit.Contains(edge.SourceId) && lit.Contains(edge.TargetId) : null;
    }

    /// <summary>Circles grow more slowly than the distances between them, so a closer view has more room.</summary>
    private double SizeOf(GraphNode node) => node.Size * Math.Sqrt(ViewModel.ZoomLevel);

    private bool IsPicked(GraphNode node) => node.Id == ViewModel.SelectedNode?.Id;

    private bool IsLit(GraphNode node) => ViewModel.LitNodeIds?.Contains(node.Id) ?? true;

    private void DrawCircles(IReadOnlyList<GraphNode> nodes, GraphPlaces places)
    {
        foreach (var node in nodes)
        {
            var (x, y) = places.Place(node, ViewModel.ZoomLevel);
            var circle = new Ellipse
            {
                Fill = BrushFor(node.NodeType),
                Opacity = IsLit(node) ? 1 : Dimmed,
                Tag = node,
            };
            circle.PointerPressed += OnNodePressed;
            circle.PointerEntered += OnNodeEntered;
            circle.PointerExited += OnNodeExited;
            AddCentered(circle, x, y, SizeOf(node));

            if (IsPicked(node))
            {
                var ring = new Ellipse
                {
                    Stroke = ThemeResources.Brush("WellTextBrush"),
                    StrokeThickness = 2,
                    IsHitTestVisible = false,
                };
                AddCentered(ring, x, y, SizeOf(node) + (PickedRingGap * 2));
            }
        }
    }

    private void AddCentered(Ellipse circle, double x, double y, double size)
    {
        (circle.Width, circle.Height) = (size, size);
        Canvas.SetLeft(circle, x - (size / 2));
        Canvas.SetTop(circle, y - (size / 2));
        GraphCanvas.Children.Add(circle);
    }

    /// <summary>
    /// The picked item and the well connected ones get their names first. A name without room is left
    /// out: the pointer and the list beside the glass still tell it.
    /// </summary>
    private void DrawNames(IReadOnlyList<GraphNode> nodes, GraphPlaces places)
    {
        var labels = new LabelPlacer(GraphCanvas.Width, GraphCanvas.Height);
        var named = nodes.Where(IsLit)
            .OrderByDescending(IsPicked)
            .ThenByDescending(node => node.ConnectionCount)
            .Select(node => (Node: node, Place: places.Place(node, ViewModel.ZoomLevel), Radius: RadiusOf(node)))
            .ToList();

        foreach (var (_, (x, y), radius) in named)
        {
            labels.ReserveCircle(x, y, radius);
        }

        foreach (var (node, (x, y), radius) in named)
        {
            var name = new TextBlock
            {
                Text = node.Label,
                Style = (Style)Application.Current.Resources["StreamDimStyle"],
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = LabelWidth * ViewModel.ZoomLevel,
                IsHitTestVisible = false,
            };
            name.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

            if (labels.TakePlaceFor(x, y, radius, name.DesiredSize.Width, name.DesiredSize.Height) is var (left, top))
            {
                Canvas.SetLeft(name, left);
                Canvas.SetTop(name, top);
                GraphCanvas.Children.Add(name);
            }
        }

        double RadiusOf(GraphNode node) => (SizeOf(node) / 2) + (IsPicked(node) ? PickedRingGap : 0);
    }

    // -- Tones -----------------------------------------------------------

    /// <summary>
    /// The tone of a kind of item, as the keys under the graph show it. The glass is dark in both
    /// modes, so these are display tones; HighContrast gets its system colors.
    /// </summary>
    public static Brush? BrushFor(GraphNodeType type) => ThemeResources.Brush(type switch
    {
        GraphNodeType.Document => "LcdPhosphorBrush",
        GraphNodeType.Collection => "GraphCollectionBrush",
        _ => "LcdAmberBrush",
    });

    /// <summary>A line to a collection or tag has its tone; one between documents is plain.</summary>
    private static Brush? LineBrush(GraphNode target) => target.NodeType == GraphNodeType.Document
        ? ThemeResources.Brush("WellTextSecondaryBrush")
        : BrushFor(target.NodeType);

    public static string FormatZoom(double zoomLevel) => Figures.Percent(zoomLevel * 100);
}
