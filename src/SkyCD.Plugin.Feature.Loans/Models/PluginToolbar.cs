using System.Collections.Generic;
using SkyCD.SDK.Capabilities.Toolbars;

namespace SkyCD.Plugin.Feature.Loans.Models;

internal sealed record PluginToolbar(string Id, string Title, int Order, IReadOnlyList<IToolbarButton> Buttons) : IToolbar;
