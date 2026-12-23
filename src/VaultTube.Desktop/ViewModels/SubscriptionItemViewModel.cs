using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VaultTube.Core.Models;

namespace VaultTube.Desktop.ViewModels;

/// <summary>One row in the subscriptions list.</summary>
public partial class SubscriptionItemViewModel : ObservableObject
{
    private readonly SubscriptionsViewModel _owner;

    public string ChannelId { get; }
    public string Name { get; }

    [ObservableProperty] private bool _notify;

    public IRelayCommand UnsubscribeCommand { get; }

    public SubscriptionItemViewModel(Subscription subscription, SubscriptionsViewModel owner)
    {
        _owner = owner;
        ChannelId = subscription.ChannelId;
        Name = subscription.Name;

        // Assign the backing field so loading doesn't write the value straight back to disk.
        _notify = subscription.Notify;

        UnsubscribeCommand = new RelayCommand(() => _owner.Remove(this));
    }

    partial void OnNotifyChanged(bool value) => _owner.SetNotify(this, value);
}
