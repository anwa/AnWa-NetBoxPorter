namespace AnWa.NetBoxPorter.Core.Profiles;

/// <summary>How the Windows application shows object types: like the NetBox menu or by API app.</summary>
public enum TreeLayout
{
    /// <summary>Menus, groups and labels of the NetBox web interface.</summary>
    Menu,

    /// <summary>Apps and endpoints of the REST API.</summary>
    Api,
}
