using PhotoGeoExplorer.Models;
using Xunit;

namespace PhotoGeoExplorer.Tests;

public class ConfirmedRoadNameTests
{
    [Theory]
    [InlineData("山の手通り", "203")]
    [InlineData(null, "1167")]
    [InlineData("丸山通", null)]
    public void FromKeepsTheNameAndTheRouteNumberOfTheCandidate(string? name, string? route)
    {
        var candidate = new RoadNameCandidate(name, route, DistanceMeters: 12.4);

        var road = ConfirmedRoadName.From(candidate);

        Assert.Equal(new ConfirmedRoadName(name, route), road);
        Assert.True(road.Matches(candidate));
    }

    [Theory]
    [InlineData("山の手通り", "203", "山の手通り", "204")]
    [InlineData("山の手通り", "203", "丸山通", "203")]
    [InlineData("山の手通り", null, null, "203")]
    public void MatchesComparesBothTheNameAndTheRouteNumber(string? name, string? route, string? otherName, string? otherRoute)
    {
        var road = new ConfirmedRoadName(name, route);

        Assert.False(road.Matches(new RoadNameCandidate(otherName, otherRoute, DistanceMeters: 5)));
    }

    [Fact]
    public void MatchesIgnoresTheDistance()
    {
        var road = new ConfirmedRoadName("丸山通", null);

        Assert.True(road.Matches(new RoadNameCandidate("丸山通", null, DistanceMeters: 49)));
    }

    // 日本語の UI で確定した名前を、英語の UI の候補（逆も同じ）と照合する
    [Theory]
    [InlineData("丸山通", null, true)]
    [InlineData("Maruyama Street", null, true)]
    [InlineData("山の手通り", null, false)]
    [InlineData("丸山通", "203", false)]
    [InlineData(null, null, false)]
    public void MatchesTheNameOfTheRoadInAnotherLanguage(string? name, string? route, bool expected)
    {
        var candidate = new RoadNameCandidate("Maruyama Street", null, DistanceMeters: 5) { OtherNames = ["丸山通"] };

        Assert.Equal(expected, new ConfirmedRoadName(name, route).Matches(candidate));
    }

    [Theory]
    // 表記が同じ候補を、別の言語の名前が同じ候補より先に選ぶ
    [InlineData("丸山通", 1)]
    [InlineData("Maruyama Street", 0)]
    [InlineData("山の手通り", -1)]
    public void FindInPrefersTheCandidateWithTheSameName(string name, int expected)
    {
        RoadNameCandidate[] candidates =
        [
            new("Maruyama Street", null, DistanceMeters: 5) { OtherNames = ["丸山通"] },
            new("丸山通", null, DistanceMeters: 20)
        ];

        Assert.Equal(expected, new ConfirmedRoadName(name, null).FindIn(candidates));
    }

    [Fact]
    public void MethodsRejectNull()
    {
        Assert.Throws<ArgumentNullException>(() => ConfirmedRoadName.From(null!));
        Assert.Throws<ArgumentNullException>(() => new ConfirmedRoadName("丸山通", null).Matches(null!));
    }
}
