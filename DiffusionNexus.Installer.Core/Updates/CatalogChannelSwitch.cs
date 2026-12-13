using DiffusionNexus.Installer.SDK.Catalog.Packaging;
using DiffusionNexus.Installer.SDK.Catalog.Updates;

namespace DiffusionNexus.Installer.Core.Updates;

/// <summary>A switch the user has been asked about and not answered yet.</summary>
/// <param name="Preview">
/// The check of the target channel, filtered for the installer. With shared folders Switch applies it only when
/// <paramref name="Downloads"/>, and for a channel with a folder it is a comparison of the two folders, with
/// nothing to download. When that channel's release could be compared as well, the removed and changed entries
/// are those the release removes or changes too, as the release has them, and what the release brings back is
/// left out (#86); offline, and wherever the release cannot speak for an entry, they are the folders'. With one
/// folder Switch applies it, as that folder's update.
/// </param>
/// <param name="Warning">
/// What the switch takes away, or null when it takes nothing away. For a channel with a folder whose
/// comparison was held against its release as a whole, the version is the release's, which can be newer than
/// what the folder holds; otherwise it is the folder's.
/// </param>
/// <param name="Downloads">
/// The target channel has no catalog on this PC yet, so Switch downloads its release. While an install runs
/// Switch only saves the choice, and the download waits for Apply.
/// </param>
public sealed record CatalogChannelSwitch(CatalogUpdateCheck Preview, ChannelSwitchWarning? Warning, bool Downloads = false)
{
    public CatalogChannel Target => Preview.Channel;
}
