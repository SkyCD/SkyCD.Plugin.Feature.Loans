using System;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Configuration;

namespace SkyCD.Plugin.Feature.Loans.Configuration;

internal sealed class ContactsConfigurationPage(LoansPlugin plugin) : IPluginConfigurationPage
{
    public string Title => plugin.ContactsTitle;
    public int Order => -30;
    public Task OpenAsync(CancellationToken cancellationToken = default) => plugin.OpenContactsAsync(cancellationToken);

    public Task<IPluginConfigurationPageInstance> CreatePageAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<IPluginConfigurationPageInstance>(new Instance(plugin));
    }

    // Contacts has explicit save and delete commands; the manager has no pending Options settings.
    private sealed class Instance(LoansPlugin plugin) : IPluginConfigurationPageInstance
    {
        private object? content;
        public object Content => content ??= plugin.CreateContactsContent();
        public bool IsChanged => false;
        public Task<bool> ValidateAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Dispose() => (content as IDisposable)?.Dispose();
    }
}
