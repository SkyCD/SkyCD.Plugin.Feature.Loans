using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Plugin.Feature.Loans.Models;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.Loans.Views;

public sealed partial class ContactMethodRowViewModel : ObservableObject
{
    private static readonly (string Kind, string Key)[] StandardTypes =
    [
        (BorrowerContactMethod.Phone, LoansKeys.ContactPhone),
        (BorrowerContactMethod.Email, LoansKeys.ContactEmail),
        (BorrowerContactMethod.Web, LoansKeys.ContactWebPage),
        (BorrowerContactMethod.Fax, LoansKeys.ContactFax),
        (BorrowerContactMethod.Messenger, LoansKeys.ContactMessenger)
    ];

    private static readonly string[] Platforms =
    [
        "BeReal", "Bluesky", "Discord", "Douyin", "Element", "Facebook", "Facebook Messenger",
        "Flickr", "Google Chat", "GroupMe", "iMessage", "Instagram", "KakaoTalk", "LINE",
        "LinkedIn", "Mastodon", "Matrix", "Microsoft Teams", "Nextdoor", "Pinterest", "QQ",
        "Reddit", "Signal", "Slack", "Snapchat", "Telegram", "Threads", "Threema", "TikTok",
        "Truth Social", "Tumblr", "Twitch", "Viber", "VK", "WeChat", "Weibo", "WhatsApp",
        "X", "Xiaohongshu (RedNote)", "YouTube", "Zalo"
    ];

    private readonly Dictionary<string, string> labels;
    private readonly Action<ContactMethodRowViewModel> remove;

    [ObservableProperty] private string type;
    [ObservableProperty] private string value;

    internal ContactMethodRowViewModel(BorrowerContactMethod method, Action<ContactMethodRowViewModel> remove)
    {
        labels = StandardTypes.ToDictionary(entry => entry.Kind, entry => LocalizationService.Current.Get(entry.Key));
        type = labels.GetValueOrDefault(method.Kind, method.Kind);
        value = method.Value;
        this.remove = remove;
        TypeOptions = labels.Values.Concat(Platforms).ToArray();
    }

    public IReadOnlyList<string> TypeOptions { get; }

    internal BorrowerContactMethod ToContactMethod()
    {
        var enteredType = Type?.Trim() ?? string.Empty;
        var kind = labels.FirstOrDefault(pair => string.Equals(pair.Value, enteredType,
            StringComparison.CurrentCultureIgnoreCase)).Key ?? enteredType;
        return new BorrowerContactMethod(kind, Value);
    }

    [RelayCommand]
    private void Remove() => remove(this);
}
