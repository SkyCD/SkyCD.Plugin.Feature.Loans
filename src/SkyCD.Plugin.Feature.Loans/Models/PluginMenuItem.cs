using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.UI.Menu;
using SkyCD.SDK.UI.Toolbars;
using SkyCD.SDK.Database.Catalog;
using SkyCD.SDK.Database.Catalog.Items;

namespace SkyCD.Plugin.Feature.Loans.Models;

internal sealed record PluginMenuItem(string CommandId, string Title, string Location = "", int Order = 0) : IPositionedMenuItem, IToolbarButton
{
    public byte[] Icon { get; init; } = [];
    public IReadOnlyCollection<IMenuItem> Submenus { get; init; } = [];
    public Func<ICatalog, IReadOnlyCollection<CatalogItem>, Task<bool>>? Enabled { get; init; }
    public Func<ICatalog, IReadOnlyCollection<CatalogItem>, CancellationToken, Task>? Run { get; init; }
    public Task<bool> IsEnabledAsync(ICatalog activeCatalog, IReadOnlyCollection<CatalogItem> selection) =>
        Enabled?.Invoke(activeCatalog, selection) ?? Task.FromResult(true);
    public Task ExecuteAsync(ICatalog activeCatalog, IReadOnlyCollection<CatalogItem> selection, CancellationToken token = default) =>
        Run?.Invoke(activeCatalog, selection, token) ?? Task.CompletedTask;
}
