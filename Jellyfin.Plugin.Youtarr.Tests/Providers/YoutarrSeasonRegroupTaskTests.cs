using System;
using System.Collections.Generic;
using System.Threading;
using Jellyfin.Plugin.Youtarr.Configuration;
using Jellyfin.Plugin.Youtarr.Providers;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Persistence;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace Jellyfin.Plugin.Youtarr.Tests.Providers;

public class YoutarrSeasonRegroupTaskTests
{
    [Fact]
    public void ResolveSeasonTarget_YearSeasonsOn_UsesPremiereYear()
    {
        var config = new PluginConfiguration { YearSeasons = true };

        var target = YoutarrSeasonRegroupTask.ResolveSeasonTarget(
            config,
            new DateTime(2024, 3, 15));

        Assert.Equal(2024, target.Index);
        Assert.Equal("Season 2024", target.Name);
    }

    [Fact]
    public void ResolveSeasonTarget_YearSeasonsOff_UsesSeasonOne()
    {
        var config = new PluginConfiguration { YearSeasons = false };

        var target = YoutarrSeasonRegroupTask.ResolveSeasonTarget(
            config,
            new DateTime(2024, 3, 15));

        Assert.Equal(1, target.Index);
        Assert.Equal("Season 1", target.Name);
    }

    [Fact]
    public void ResolveSeasonTarget_Undated_UsesSpecials()
    {
        var config = new PluginConfiguration { YearSeasons = true };

        var target = YoutarrSeasonRegroupTask.ResolveSeasonTarget(config, null);

        Assert.Equal(0, target.Index);
        Assert.Equal("Specials", target.Name);
    }

    [Fact]
    public void BuildEpisodeSeasonLinkage_ContainsFullIdentityTuple()
    {
        var seriesId = Guid.NewGuid();
        var seasonId = Guid.NewGuid();
        var premiereDate = new DateTime(2022, 8, 1);

        var linkage = YoutarrSeasonRegroupTask.BuildEpisodeSeasonLinkage(
            seriesId,
            "Channel Name",
            seasonId,
            2022,
            "Season 2022",
            premiereDate,
            premiereDate.Year);

        Assert.Equal(2022, linkage.ParentIndexNumber);
        Assert.Equal(seasonId, linkage.SeasonId);
        Assert.Equal("Season 2022", linkage.SeasonName);
        Assert.Equal(seriesId, linkage.SeriesId);
        Assert.Equal("Channel Name", linkage.SeriesName);
        Assert.Equal(premiereDate, linkage.PremiereDate);
        Assert.Equal(2022, linkage.ProductionYear);
    }

    [Fact]
    public void BuildEpisodeSeasonLinkage_UndatedVideo_KeepsDateAddedWithoutInventingProductionYear()
    {
        var dateAdded = new DateTime(2026, 9, 4);

        var linkage = YoutarrSeasonRegroupTask.BuildEpisodeSeasonLinkage(
            Guid.NewGuid(),
            "Channel Name",
            Guid.NewGuid(),
            0,
            "Specials",
            dateAdded,
            productionYear: null);

        Assert.Equal(dateAdded, linkage.PremiereDate);
        Assert.Null(linkage.ProductionYear);
    }

    [Fact]
    public void ApplyEpisodeSeasonLinkage_ReconcilesEpisodeIdentityTuple()
    {
        var seriesId = Guid.NewGuid();
        var seasonId = Guid.NewGuid();
        var season = new Season { Id = seasonId };
        var episode = new Episode();
        var premiereDate = new DateTime(2021, 6, 7);
        var linkage = YoutarrSeasonRegroupTask.BuildEpisodeSeasonLinkage(
            seriesId,
            "Series",
            seasonId,
            2021,
            "Season 2021",
            premiereDate,
            premiereDate.Year);

        var changed = YoutarrSeasonRegroupTask.ApplyEpisodeSeasonLinkage(episode, season, linkage);

        Assert.True(changed);
        Assert.Equal(seasonId, episode.ParentId);
        Assert.Equal(seasonId, episode.SeasonId);
        Assert.Equal(2021, episode.ParentIndexNumber);
        Assert.Equal("Season 2021", episode.SeasonName);
        Assert.Equal(seriesId, episode.SeriesId);
        Assert.Equal("Series", episode.SeriesName);
        Assert.Equal(premiereDate, episode.PremiereDate);
        Assert.Equal(2021, episode.ProductionYear);
        Assert.False(YoutarrSeasonRegroupTask.ApplyEpisodeSeasonLinkage(episode, season, linkage));
    }

    [Fact]
    public void ResolveDeleteItemAction_PrefersPersistenceServiceWhenAvailable()
    {
        var deletedByPersistence = new List<Guid>();
        var persistenceService = new FakePersistenceService(deletedByPersistence);
        var repositoryMock = new Mock<IItemRepository>(MockBehavior.Strict);
        var serviceProvider = new StubServiceProvider(new Dictionary<Type, object>
        {
            [typeof(IFakeItemPersistenceService)] = persistenceService,
            [typeof(IItemRepository)] = repositoryMock.Object,
        });

        var deleteItems = YoutarrSeasonRegroupTask.ResolveDeleteItemAction(
            serviceProvider,
            typeof(IFakeItemPersistenceService),
            typeof(IItemRepository));

        Assert.NotNull(deleteItems);
        var id = Guid.NewGuid();
        deleteItems!(new[] { id });

        Assert.Equal(new[] { id }, deletedByPersistence);
        repositoryMock.VerifyNoOtherCalls();
    }

    [Fact]
    public void ResolveDeleteItemAction_Jellyfin12Shape_BindsPersistenceServiceWhenRepositoryLacksDeleteItem()
    {
        var deleted = new List<Guid>();
        var persistenceService = new ExplicitFakePersistenceService(deleted);
        var serviceProvider = new StubServiceProvider(new Dictionary<Type, object>
        {
            [typeof(IFakeItemPersistenceService)] = persistenceService,
            [typeof(IFakeJellyfin12ItemRepository)] = new FakeJellyfin12ItemRepository(),
        });

        var deleteItems = YoutarrSeasonRegroupTask.ResolveDeleteItemAction(
            serviceProvider,
            typeof(IFakeItemPersistenceService),
            typeof(IFakeJellyfin12ItemRepository));

        Assert.NotNull(deleteItems);
        var id = Guid.NewGuid();
        deleteItems!(new[] { id });

        Assert.Equal(new[] { id }, deleted);
    }

    [Fact]
    public void ResolveDeleteItemAction_Jellyfin1011Shape_FallsBackToItemRepository()
    {
        IReadOnlyList<Guid>? deleted = null;
        var repositoryMock = new Mock<IItemRepository>();
        repositoryMock
            .Setup(repo => repo.DeleteItem(It.IsAny<IReadOnlyList<Guid>>()))
            .Callback<IReadOnlyList<Guid>>(ids => deleted = ids);

        var serviceProvider = new StubServiceProvider(new Dictionary<Type, object>
        {
            [typeof(IItemRepository)] = repositoryMock.Object,
        });

        var deleteItems = YoutarrSeasonRegroupTask.ResolveDeleteItemAction(serviceProvider);

        Assert.NotNull(deleteItems);
        var id = Guid.NewGuid();
        deleteItems!(new[] { id });

        Assert.NotNull(deleted);
        Assert.Equal(new[] { id }, deleted!);
    }

    [Fact]
    public void ResolveDeleteItemAction_PersistenceServiceUnregistered_FallsBackToItemRepository()
    {
        IReadOnlyList<Guid>? deleted = null;
        var repositoryMock = new Mock<IItemRepository>();
        repositoryMock
            .Setup(repo => repo.DeleteItem(It.IsAny<IReadOnlyList<Guid>>()))
            .Callback<IReadOnlyList<Guid>>(ids => deleted = ids);

        var serviceProvider = new StubServiceProvider(new Dictionary<Type, object>
        {
            [typeof(IItemRepository)] = repositoryMock.Object,
        });

        var deleteItems = YoutarrSeasonRegroupTask.ResolveDeleteItemAction(
            serviceProvider,
            typeof(IFakeItemPersistenceService),
            typeof(IItemRepository));

        Assert.NotNull(deleteItems);
        var id = Guid.NewGuid();
        deleteItems!(new[] { id });

        Assert.NotNull(deleted);
        Assert.Equal(new[] { id }, deleted!);
    }

    [Fact]
    public void ResolveDeleteItemAction_NeitherServiceAvailable_ReturnsNull()
    {
        var serviceProvider = new StubServiceProvider(new Dictionary<Type, object>
        {
            [typeof(IFakeJellyfin12ItemRepository)] = new FakeJellyfin12ItemRepository(),
            [typeof(IFakeWrongSignatureDeleteService)] = new FakeWrongSignatureDeleteService(),
        });

        var deleteItems = YoutarrSeasonRegroupTask.ResolveDeleteItemAction(
            serviceProvider,
            typeof(IFakeWrongSignatureDeleteService),
            typeof(IFakeJellyfin12ItemRepository));

        Assert.Null(deleteItems);
    }

    [Fact]
    public void DeletePhantomSeasons_DeletesOnlyUnpopulatedUnprotectedSeasons()
    {
        var populatedSeason = new Season { Id = Guid.NewGuid(), Name = "Season 2026", IndexNumber = 2026 };
        var protectedSeason = new Season { Id = Guid.NewGuid(), Name = "Protected", IndexNumber = 2025 };
        var phantomSeason = new Season
        {
            Id = Guid.NewGuid(),
            Name = "Channel - Video - abc123",
            ParentId = Guid.NewGuid(),
            SeriesId = Guid.NewGuid(),
            SeriesName = "Channel",
        };
        var deletedIds = new List<Guid>();
        var logger = new Mock<ILogger<YoutarrSeasonRegroupTask>>();

        YoutarrSeasonRegroupTask.DeletePhantomSeasons(
            new[] { populatedSeason, protectedSeason, phantomSeason },
            new HashSet<Guid> { populatedSeason.Id },
            new HashSet<Guid> { protectedSeason.Id },
            "Channel",
            new Lazy<Action<IReadOnlyList<Guid>>?>(() => ids => deletedIds.AddRange(ids)),
            logger.Object,
            CancellationToken.None);

        Assert.Equal(new[] { phantomSeason.Id }, deletedIds);
        Assert.Equal(Guid.Empty, phantomSeason.ParentId);
        Assert.Equal(Guid.Empty, phantomSeason.SeriesId);
        Assert.Null(phantomSeason.SeriesName);
    }

    [Fact]
    public void DeletePhantomSeasons_WhenNoDeleteActionAvailable_DoesNotThrowOrMutateSeason()
    {
        var originalParentId = Guid.NewGuid();
        var originalSeriesId = Guid.NewGuid();
        var phantomSeason = new Season
        {
            Id = Guid.NewGuid(),
            Name = "Channel - Video - abc123",
            ParentId = originalParentId,
            SeriesId = originalSeriesId,
            SeriesName = "Channel",
        };
        var logger = new Mock<ILogger<YoutarrSeasonRegroupTask>>();

        YoutarrSeasonRegroupTask.DeletePhantomSeasons(
            new[] { phantomSeason },
            new HashSet<Guid>(),
            new HashSet<Guid>(),
            "Channel",
            new Lazy<Action<IReadOnlyList<Guid>>?>(() => null),
            logger.Object,
            CancellationToken.None);

        Assert.Equal(originalParentId, phantomSeason.ParentId);
        Assert.Equal(originalSeriesId, phantomSeason.SeriesId);
        Assert.Equal("Channel", phantomSeason.SeriesName);
    }

    [Fact]
    public void DeletePhantomSeasons_WhenNoPhantomSeasons_DoesNotResolveDeleteAction()
    {
        var populatedSeason = new Season { Id = Guid.NewGuid(), Name = "Season 2026", IndexNumber = 2026 };
        var resolved = false;
        var logger = new Mock<ILogger<YoutarrSeasonRegroupTask>>();

        YoutarrSeasonRegroupTask.DeletePhantomSeasons(
            new[] { populatedSeason },
            new HashSet<Guid> { populatedSeason.Id },
            new HashSet<Guid>(),
            "Channel",
            new Lazy<Action<IReadOnlyList<Guid>>?>(() =>
            {
                resolved = true;
                return null;
            }),
            logger.Object,
            CancellationToken.None);

        Assert.False(resolved);
    }

    private interface IFakeItemPersistenceService
    {
        void DeleteItem(IReadOnlyList<Guid> ids);
    }

    private interface IFakeJellyfin12ItemRepository
    {
    }

    private interface IFakeWrongSignatureDeleteService
    {
        int DeleteItem(IReadOnlyList<Guid> ids);
    }

    private sealed class FakePersistenceService : IFakeItemPersistenceService
    {
        private readonly List<Guid> _deleted;

        public FakePersistenceService(List<Guid> deleted) => _deleted = deleted;

        public void DeleteItem(IReadOnlyList<Guid> ids) => _deleted.AddRange(ids);
    }

    private sealed class ExplicitFakePersistenceService : IFakeItemPersistenceService
    {
        private readonly List<Guid> _deleted;

        public ExplicitFakePersistenceService(List<Guid> deleted) => _deleted = deleted;

        void IFakeItemPersistenceService.DeleteItem(IReadOnlyList<Guid> ids) => _deleted.AddRange(ids);
    }

    private sealed class FakeJellyfin12ItemRepository : IFakeJellyfin12ItemRepository
    {
    }

    private sealed class FakeWrongSignatureDeleteService : IFakeWrongSignatureDeleteService
    {
        public int DeleteItem(IReadOnlyList<Guid> ids) => ids.Count;
    }

    private sealed class StubServiceProvider : IServiceProvider
    {
        private readonly Dictionary<Type, object> _services;

        public StubServiceProvider(Dictionary<Type, object> services) => _services = services;

        public object? GetService(Type serviceType) =>
            _services.TryGetValue(serviceType, out var service) ? service : null;
    }
}
