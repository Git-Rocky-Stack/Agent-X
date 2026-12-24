using AgentX.App.Helpers;
using AgentX.Core.Services.Intelligence;
using AgentX.Core.Services.Intelligence.Models;
using AgentX.Core.Services.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

/// <summary>An item of the graph as the side plate lists it.</summary>
public sealed record GraphRow(GraphNode Node, string Detail)
{
    public string Name => Node.Label;

    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => Name;
}

/// <summary>Rows under one heading, which is empty when the plate's own title already says it.</summary>
public sealed record GraphRowGroup(string Title, IReadOnlyList<GraphRow> Rows)
{
    public int Count => Rows.Count;
}

/// <summary>
/// The Knowledge Graph page: the graph itself, which of its items are lit, and the list beside it. The
/// page's code-behind draws what this describes.
/// </summary>
/// <remarks>
/// One thing decides what is lit: the picked item with everything it is connected to, or else the
/// matches of the search. The list always names the same items, so the graph can also be read and
/// walked through with the keyboard.
/// </remarks>
public partial class KnowledgeGraphViewModel : ObservableObject
{
    /// <summary>The whole graph fits the glass; there is nothing to see further out.</summary>
    public const double WholeGraph = 1.0;

    private const double ClosestZoom = 4.0;
    private const double ZoomStep = 0.5;
    private const int MostConnectedRows = 10;

    private readonly IKnowledgeGraphService _graphService;
    private readonly ILocalizationService _localization;

    /// <summary>The build in progress, if any; a new build or leaving the page cancels it.</summary>
    private CancellationTokenSource? _buildCts;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGraph))]
    private KnowledgeGraphData? _graphData;

    /// <summary>The vault was read and holds nothing to draw. Stays false while that is not known.</summary>
    [ObservableProperty]
    private bool _isEmpty;

    [ObservableProperty]
    private string _loadError = string.Empty;

    [ObservableProperty]
    private string _connectionSummary = string.Empty;

    [ObservableProperty]
    private bool _showDocuments = true;

    [ObservableProperty]
    private bool _showCollections = true;

    [ObservableProperty]
    private bool _showTags = true;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDocumentSelected))]
    [NotifyPropertyChangedFor(nameof(SelectedDetail))]
    private GraphNode? _selectedNode;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ZoomInCommand))]
    [NotifyCanExecuteChangedFor(nameof(ZoomOutCommand))]
    [NotifyCanExecuteChangedFor(nameof(ResetZoomCommand))]
    private double _zoomLevel = WholeGraph;

    /// <summary>What the side plate lists.</summary>
    [ObservableProperty]
    private IReadOnlyList<GraphRowGroup> _groups = [];

    [ObservableProperty]
    private string _plateTitle;

    /// <summary>How many items match the search; empty while there is none.</summary>
    [ObservableProperty]
    private string _matchCount = string.Empty;

    /// <summary>Why the side plate lists nothing; empty when it does.</summary>
    [ObservableProperty]
    private string _plateNote;

    /// <summary>The lit items; null while all of them look alike.</summary>
    [ObservableProperty]
    private IReadOnlySet<string>? _litNodeIds;

    public KnowledgeGraphViewModel(IKnowledgeGraphService graphService, ILocalizationService localization)
    {
        _graphService = graphService ?? throw new ArgumentNullException(nameof(graphService));
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        _plateTitle = _localization.GetString("Graph_MostConnected");
        _plateNote = _localization.GetString("Graph_PlateNote");
    }

    public bool HasGraph => GraphData is { Nodes.Count: > 0 };

    public bool IsDocumentSelected => SelectedNode?.NodeType == GraphNodeType.Document;

    /// <summary>The file type of a picked document, and how many connections the picked item has.</summary>
    public string SelectedDetail => SelectedNode switch
    {
        null => string.Empty,
        { FileType: { Length: > 0 } fileType } node =>
            _localization.GetString("Graph_RowDetail", fileType, node.ConnectionCount),
        var node => _localization.GetString("Graph_ConnectionCount", node.ConnectionCount),
    };

    /// <summary>
    /// Builds the graph from the vault as it is now. The awaits stay on the UI context because every
    /// property set afterwards is bound.
    /// </summary>
    public async Task InitializeAsync()
    {
        // A refresh supersedes a build that is still laying out the previous graph
        _buildCts?.Cancel();
        var cts = new CancellationTokenSource();
        _buildCts = cts;

        IsLoading = true;
        LoadError = string.Empty;

        try
        {
            var graph = await _graphService.BuildGraphAsync(cts.Token);
            var selectedId = SelectedNode?.Id;

            GraphData = graph;
            IsEmpty = graph.Nodes.Count == 0;
            ConnectionSummary = _localization.GetString("Graph_ConnectionCount", graph.Edges.Count);
            SelectedNode = graph.Nodes.FirstOrDefault(node => node.Id == selectedId);
            Describe();

            Log.Information(
                "Knowledge graph loaded: {Nodes} nodes, {Edges} edges", graph.Nodes.Count, graph.Edges.Count);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            Log.Debug("Knowledge graph build cancelled");
        }
        catch (Exception ex)
        {
            // The graph drawn before stays: it is still what the vault held then
            Log.Error(ex, "Failed to build knowledge graph");
            LoadError = _localization.GetString("Graph_BuildFailed");
        }
        finally
        {
            // A newer build owns the loading state once it has started
            if (ReferenceEquals(_buildCts, cts))
            {
                _buildCts = null;
                IsLoading = false;
            }

            cts.Dispose();
        }
    }

    /// <summary>
    /// Stops a graph build in progress, for example when the page is closed, so the layout
    /// does not keep a CPU core busy for a graph nobody will see.
    /// </summary>
    public void CancelBuild() => _buildCts?.Cancel();

    [RelayCommand]
    private Task RefreshGraphAsync() => InitializeAsync();

    /// <summary>Picks an item; picking the picked one again lets go of it.</summary>
    [RelayCommand]
    private void SelectNode(GraphNode? node) =>
        SelectedNode = node is not null && node.Id == SelectedNode?.Id ? null : node;

    [RelayCommand]
    private void ClearSelection() => SelectedNode = null;

    /// <summary>Picks the first match of the search, so Enter in the search field leads on.</summary>
    [RelayCommand]
    private void SelectFirstMatch()
    {
        if (Matches().FirstOrDefault() is { } match)
        {
            SelectedNode = match;
        }
    }

    [RelayCommand(CanExecute = nameof(CanZoomIn))]
    private void ZoomIn() => ZoomLevel = Math.Min(ZoomLevel + ZoomStep, ClosestZoom);

    private bool CanZoomIn() => ZoomLevel < ClosestZoom;

    [RelayCommand(CanExecute = nameof(CanZoomOut))]
    private void ZoomOut() => ZoomLevel = Math.Max(ZoomLevel - ZoomStep, WholeGraph);

    [RelayCommand(CanExecute = nameof(CanZoomOut))]
    private void ResetZoom() => ZoomLevel = WholeGraph;

    private bool CanZoomOut() => ZoomLevel > WholeGraph;

    partial void OnSelectedNodeChanged(GraphNode? value) => Describe();

    /// <summary>A new search lets go of the picked item: its answer would be hidden behind it.</summary>
    partial void OnSearchTextChanged(string value)
    {
        if (SelectedNode is not null)
        {
            SelectedNode = null;
        }
        else
        {
            Describe();
        }
    }

    /// <summary>What an item is and how many connections it has.</summary>
    public string CaptionOf(GraphNode node) =>
        _localization.GetString("Graph_RowDetail", KindOf(node), node.ConnectionCount);

    // -- What is lit and listed ------------------------------------------

    private void Describe()
    {
        if (GraphData is not { } graph)
        {
            return;
        }

        MatchCount = string.Empty;

        if (SelectedNode is { } selected)
        {
            DescribeSelected(graph, selected);
        }
        else if (!string.IsNullOrWhiteSpace(SearchText))
        {
            DescribeMatches();
        }
        else
        {
            DescribeWhole(graph);
        }
    }

    private void DescribeSelected(KnowledgeGraphData graph, GraphNode selected)
    {
        var nodes = graph.Nodes.ToDictionary(node => node.Id);
        var neighbors = graph.Edges
            .Where(edge => edge.SourceId == selected.Id || edge.TargetId == selected.Id)
            .Select(edge => (Id: edge.SourceId == selected.Id ? edge.TargetId : edge.SourceId, edge.Weight))
            .Where(link => nodes.ContainsKey(link.Id))
            .Select(link => (Node: nodes[link.Id], link.Weight))
            .OrderByDescending(link => link.Weight)
            .ThenByDescending(link => link.Node.ConnectionCount)
            .ThenBy(link => link.Node.Label, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        GraphRowGroup Group(GraphNodeType type, string title) => new(
            title,
            neighbors
                .Where(link => link.Node.NodeType == type)
                .Select(link => new GraphRow(link.Node, DetailOf(selected, link.Node, link.Weight)))
                .ToList());

        LitNodeIds = neighbors.Select(link => link.Node.Id).Append(selected.Id).ToHashSet();
        List(
            KindOf(selected),
            [
                Group(GraphNodeType.Collection, _localization.GetString("Graph_Collections2Text/Text")),
                Group(GraphNodeType.Tag, _localization.GetString("Graph_Tags2Text/Text")),
                Group(GraphNodeType.Document, _localization.GetString("Graph_DocumentsText/Text")),
            ],
            _localization.GetString("Graph_NothingConnected"));
    }

    private void DescribeMatches()
    {
        var matches = Matches();

        LitNodeIds = matches.Count > 0 ? matches.Select(node => node.Id).ToHashSet() : null;
        MatchCount = matches.Count > 0 ? Figures.Grouped(matches.Count) : string.Empty;
        List(
            _localization.GetString("Graph_Matches"),
            [Listed(string.Empty, matches)],
            _localization.GetString("Graph_NoMatches"));
    }

    private void DescribeWhole(KnowledgeGraphData graph)
    {
        var connected = graph.Nodes
            .Where(node => node.ConnectionCount > 0)
            .OrderByDescending(node => node.ConnectionCount)
            .ThenBy(node => node.Label, StringComparer.CurrentCultureIgnoreCase)
            .Take(MostConnectedRows);
        var alone = graph.Nodes
            .Where(node => node.ConnectionCount == 0)
            .OrderBy(node => node.Label, StringComparer.CurrentCultureIgnoreCase);

        LitNodeIds = null;
        List(
            _localization.GetString("Graph_MostConnected"),
            [
                Listed(string.Empty, connected),
                Listed(_localization.GetString("Graph_NotConnected"), alone),
            ],
            _localization.GetString("Graph_PlateNote"));
    }

    private void List(string title, IEnumerable<GraphRowGroup> groups, string noteWhenEmpty)
    {
        PlateTitle = title;
        Groups = groups.Where(group => group.Count > 0).ToList();
        PlateNote = Groups.Count > 0 ? string.Empty : noteWhenEmpty;
    }

    private GraphRowGroup Listed(string title, IEnumerable<GraphNode> nodes) => new(
        title,
        nodes.Select(node => new GraphRow(node, CaptionOf(node))).ToList());

    /// <summary>Two documents are joined by what they have in common; the kind stands in the heading.</summary>
    private string DetailOf(GraphNode selected, GraphNode neighbor, double weight) =>
        selected.NodeType == GraphNodeType.Document && neighbor.NodeType == GraphNodeType.Document
            ? _localization.GetString("Graph_InCommon", (int)weight)
            : _localization.GetString("Graph_ConnectionCount", neighbor.ConnectionCount);

    /// <summary>The items whose name or file type contains the search, those that start with it first.</summary>
    private List<GraphNode> Matches()
    {
        var query = SearchText.Trim();
        if (query.Length == 0 || GraphData is not { } graph)
        {
            return [];
        }

        return graph.Nodes
            .Where(node => node.Label.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                || string.Equals(node.FileType, query, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(node => node.Label.StartsWith(query, StringComparison.CurrentCultureIgnoreCase))
            .ThenBy(node => node.Label, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private string KindOf(GraphNode node) => node.NodeType switch
    {
        GraphNodeType.Document => _localization.GetString("Graph_NodeTypeDocument"),
        GraphNodeType.Collection => _localization.GetString("Graph_NodeTypeCollection"),
        _ => _localization.GetString("Graph_NodeTypeTag"),
    };
}
