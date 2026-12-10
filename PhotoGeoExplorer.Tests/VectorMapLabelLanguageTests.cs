using System.Xml.Linq;
using PhotoGeoExplorer.Models;
using PhotoGeoExplorer.Panes.Map;
using PhotoGeoExplorer.Services;
using PhotoMapStudio.Rendering;
using Xunit;

namespace PhotoGeoExplorer.Tests;

/// <summary>ベクター地図の地名・道路名の言語が、UI の言語に合わせて描き方へ渡ること</summary>
public sealed class VectorMapLabelLanguageTests
{
    [Theory]
    [InlineData("ja-JP", true)]
    [InlineData("en-US", false)]
    public void EachUiLanguageDeclaresItsLabelLanguage(string uiLanguage, bool japanese)
    {
        var path = Path.Combine(FindRepositoryRoot(), "PhotoGeoExplorer", "Strings", uiLanguage, "Resources.resw");
        var value = XDocument.Load(path).Root!.Elements("data")
            .Single(element => (string?)element.Attribute("name") == "MapLabelLanguage")
            .Element("value")!.Value;

        Assert.Same(
            japanese ? OpenMapTilesLabelLanguage.Japanese : OpenMapTilesLabelLanguage.English,
            VectorTileRendererFactory.ResolveLabelLanguage(value));
    }

    [Theory]
    [InlineData("ja", true)]
    [InlineData("en", false)]
    [InlineData("MapLabelLanguage", false)]
    public void RoadNameCandidatesUseTheSameLanguageAsTheMapLabels(string resourceValue, bool japanese)
    {
        Assert.Equal(
            japanese ? RoadNameLanguage.Japanese : RoadNameLanguage.English,
            VectorTileRendererFactory.ResolveRoadNameLanguage(resourceValue));
    }

    [Theory]
    [InlineData(false, false, "openmaptiles", "openmaptiles-en")]
    [InlineData(false, true, "openmaptiles-road-name-priority", "openmaptiles-road-name-priority-en")]
    [InlineData(true, false, "openmaptiles-road-overlay", "openmaptiles-road-overlay-en")]
    public void LabelLanguageReachesEveryOpenFreeMapStyle(bool roadOverlay, bool roadNamePriority, string japaneseStyle, string englishStyle)
    {
        var directory = Directory.CreateTempSubdirectory("pge-label-language-").FullName;
        try
        {
            using (var japanese = Create(directory, roadOverlay, roadNamePriority, labelLanguage: null))
            using (var english = Create(directory, roadOverlay, roadNamePriority, OpenMapTilesLabelLanguage.English))
            {
                Assert.Equal(japaneseStyle, japanese.StyleId);
                Assert.Equal(englishStyle, english.StyleId);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static TileVectorMapRenderer Create(string directory, bool roadOverlay, bool roadNamePriority, OpenMapTilesLabelLanguage? labelLanguage)
        => new(
            directory,
            "PhotoGeoExplorer.Tests/1.0",
            sourceType: MapTileSourceType.OpenFreeMapVector,
            roadOverlay: roadOverlay,
            roadNamePriority: roadNamePriority,
            labelLanguage: labelLanguage);

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "PhotoGeoExplorer.sln")))
        {
            current = current.Parent;
        }

        return current?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }
}
