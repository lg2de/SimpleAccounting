// <copyright>
//     Copyright (c) Lukas Grützmacher. All rights reserved.
// </copyright>

namespace lg2de.SimpleAccounting.UnitTests.Extensions;

using System;
using System.Collections.Generic;
using System.Linq;
using lg2de.SimpleAccounting.Extensions;
using Octokit;
using Xunit;

public class GithubReleaseExtensionTests
{
    [Theory]
    [InlineData("2.0.0", "2.0.0", null)]
    [InlineData("2.0.0", "2.0.1", "2.0.1")]
    [InlineData("2.0.0", "2.1.0", "2.1.0")]
    [InlineData("2.1.0", "2.0.0", null)]
    [InlineData("2.0.0-beta1", "2.0.0-beta1", null)]
    [InlineData("2.0.0-beta1", "2.0.0-beta2", "2.0.0-beta2")]
    [InlineData("2.0.0-beta1", "2.0.1-beta1", "2.0.1-beta1")]
    [InlineData("2.0.0-beta2", "2.0.0-beta1", null)]
    [InlineData("2.0.0", "2.0.0-beta1", null)] // release is greater than beta
    [InlineData("2.0.0-beta1", "2.0.0", "2.0.0")] // update to release
    [InlineData("2.0.0", "2.0.1-beta1", null)] // do not update to beta
    [InlineData("2.0.0", "2.0.0-rc1", null)] // release is greater than pre-release not marked as such
    [InlineData("3.9.0", "3.10.0", "3.10.0")] // numeric comparison
    [InlineData("3.10.0", "3.9.0", null)]
    [InlineData("9.0.0", "10.0.0", "10.0.0")]
    [InlineData("2.0.0-beta9", "2.0.0-beta10", "2.0.0-beta10")]
    [InlineData("2.0.0-beta10", "2.0.0-beta9", null)]
    [InlineData("2.0.0-alpha2", "2.0.0-beta1", "2.0.0-beta1")]
    [InlineData("2.0.0-beta", "2.0.0-rc", "2.0.0-rc")]
    [InlineData("DEVEL", "2.0.0", null)] // development build
    [InlineData("DEVEL-abcdef12", "2.0.0", null)]
    [InlineData("2.0.0", "invalid", null)]
    public void GetNewRelease_TestScenarios(
        string currentVersion,
        string availableVersion,
        string expectedVersion)
    {
        var result = CreateRelease(availableVersion).GetNewRelease(currentVersion);

        if (string.IsNullOrEmpty(expectedVersion))
        {
            result.Should().BeNull();
        }
        else
        {
            result.Should().BeEquivalentTo(new { TagName = expectedVersion });
        }
    }

    [Fact]
    public void GetNewRelease_AssetNotAvailable_VersionIgnored()
    {
        var releases = CreateRelease("2.1.0", assetName1: null);
        var result = releases.GetNewRelease("2.0.0");

        result.Should().BeNull();
    }

    [Theory]
    [InlineData("2.4.1", "2.5.0,3.0.0,2.4.1,2.4.0", "3.0.0")] // a version was skipped
    [InlineData("2.4.1", "3.0.0,2.5.0", "3.0.0")]
    [InlineData("2.0.0-beta1", "2.0.0-beta2,2.0.0", "2.0.0")]
    [InlineData("2.0.0-beta1", "2.0.0-beta2,2.0.1-beta1", "2.0.1-beta1")]
    [InlineData("2.0.0", "2.1.0,2.2.0-beta1", "2.1.0")]
    public void GetNewRelease_SeveralNewerReleases_LatestSelected(
        string currentVersion, string availableVersions, string expectedVersion)
    {
        var releases = availableVersions.Split(',').SelectMany(tag => CreateRelease(tag)).ToList();

        var result = releases.GetNewRelease(currentVersion);

        result.Should().BeEquivalentTo(new { TagName = expectedVersion });
    }

    [Fact]
    public void GetNewRelease_LatestReleaseWithoutAssets_PreviousReleaseSelected()
    {
        var releases = CreateRelease("3.1.0", assetName1: null).Concat(CreateRelease("3.0.0")).ToList();

        var result = releases.GetNewRelease("2.0.0");

        result.Should().BeEquivalentTo(new { TagName = "3.0.0" });
    }

    internal static IReadOnlyList<Release> CreateRelease(
        string tag, string assetName1 = "x.zip", string assetName2 = null)
    {
        Type releaseType = typeof(Release);
        var tagProperty = releaseType.GetProperty(nameof(Release.TagName))!;
        var preReleaseProperty = releaseType.GetProperty(nameof(Release.Prerelease))!;
        var assetsProperty = releaseType.GetProperty(nameof(Release.Assets))!;
        var release = new Release();
        tagProperty.SetValue(release, tag);
        if (tag.Contains("beta", StringComparison.Ordinal))
        {
            preReleaseProperty.SetValue(release, true);
        }

        if (assetName1 != null)
        {
            var assets = new List<ReleaseAsset> { new TestingRelease(assetName1) };
            assetsProperty.SetValue(release, assets);
            if (assetName2 != null)
            {
                assets.Add(new TestingRelease(assetName2));
            }
        }

        return new List<Release> { release };
    }

    private class TestingRelease : ReleaseAsset
    {
        public TestingRelease(string name)
            : base(
                url: string.Empty, id: 1, nodeId: string.Empty, name, label: string.Empty, state: string.Empty,
                contentType: string.Empty, size: 0, downloadCount: 0, createdAt: DateTimeOffset.MinValue,
                updatedAt: DateTimeOffset.MinValue, browserDownloadUrl: $"https://github.com/download/{name}",
                new Author())
        {
        }
    }
}
