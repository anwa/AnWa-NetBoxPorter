using AnWa.NetBoxPorter.Core.Schema;

namespace AnWa.NetBoxPorter.Core.Keys;

/// <summary>Where the key of a type comes from.</summary>
public enum NaturalKeySource
{
    /// <summary>The table of known NetBox types.</summary>
    Table,

    /// <summary>The default rule for types the table does not know (slug, parent and name, or name).</summary>
    Default,

    /// <summary>The type has no natural key; its objects can only be resolved within one export.</summary>
    None,
}

/// <summary>The natural key of an object type: the fields that identify an object in any instance.</summary>
/// <param name="Type">Type name, for example <c>dcim.device</c>.</param>
/// <param name="Fields">Field names as in the export file; empty for <see cref="NaturalKeySource.None"/>.</param>
/// <param name="Source">Where the key comes from.</param>
public sealed record NaturalKey(string Type, IReadOnlyList<string> Fields, NaturalKeySource Source)
{
    public bool HasKey => Fields.Count > 0;

    public override string ToString() => HasKey ? $"{Type}({string.Join(", ", Fields)})" : $"{Type}(—)";
}

/// <summary>
/// Natural keys of the NetBox types. The table follows the unique constraints of NetBox 4.5 to 4.7; a key field can be
/// a reference, whose own key is then part of the key (a device type is <c>manufacturer</c> and <c>slug</c>, the
/// manufacturer is its <c>slug</c>). Types the table does not know, for example of a newer NetBox, get the default rule;
/// a table entry whose fields the schema does not have falls back to it as well.
/// </summary>
public static class NaturalKeyTable
{
    /// <summary>Reference fields that make a name unique when the default rule applies, in this order.</summary>
    private static readonly string[] DefaultParents = ["device", "device_type", "module_type", "virtual_machine", "site", "parent"];

    private static readonly string[] TemplateKey = ["device_type", "module_type", "name"];
    private static readonly string[] ComponentKey = ["device", "name"];

    private static readonly Dictionary<string, string[]> Entries = new(StringComparer.Ordinal)
    {
        // circuits
        ["circuits.circuitgroupassignment"] = ["group", "member"],
        ["circuits.circuitgroup"] = ["slug"],
        ["circuits.circuittermination"] = ["circuit", "term_side"],
        ["circuits.circuittype"] = ["slug"],
        ["circuits.circuit"] = ["provider", "cid"],
        ["circuits.provideraccount"] = ["provider", "account"],
        ["circuits.providernetwork"] = ["provider", "name"],
        ["circuits.provider"] = ["slug"],
        ["circuits.virtualcircuittermination"] = ["virtual_circuit", "interface"],
        ["circuits.virtualcircuittype"] = ["slug"],
        ["circuits.virtualcircuit"] = ["provider_network", "cid"],

        // core
        ["core.datasource"] = ["name"],

        // dcim
        ["dcim.cablebundle"] = ["name"],
        ["dcim.cable"] = ["a_terminations", "b_terminations"],
        ["dcim.consoleporttemplate"] = TemplateKey,
        ["dcim.consoleport"] = ComponentKey,
        ["dcim.consoleserverporttemplate"] = TemplateKey,
        ["dcim.consoleserverport"] = ComponentKey,
        ["dcim.coolingfeed"] = ["cooling_source", "name"],
        ["dcim.coolingintaketemplate"] = TemplateKey,
        ["dcim.coolingintake"] = ComponentKey,
        ["dcim.coolingoutflowtemplate"] = TemplateKey,
        ["dcim.coolingoutflow"] = ComponentKey,
        ["dcim.coolingsource"] = ["site", "name"],
        ["dcim.devicebaytemplate"] = ["device_type", "name"],
        ["dcim.devicebay"] = ComponentKey,
        ["dcim.devicerole"] = ["slug"],
        ["dcim.devicetype"] = ["manufacturer", "slug"],
        ["dcim.device"] = ["site", "tenant", "name"],
        ["dcim.frontporttemplate"] = TemplateKey,
        ["dcim.frontport"] = ComponentKey,
        ["dcim.interfacetemplate"] = TemplateKey,
        ["dcim.interface"] = ComponentKey,
        ["dcim.inventoryitemrole"] = ["slug"],
        ["dcim.inventoryitemtemplate"] = ["device_type", "parent", "name"],
        ["dcim.inventoryitem"] = ["device", "parent", "name"],
        ["dcim.location"] = ["site", "parent", "slug"],
        ["dcim.macaddress"] = ["mac_address", "assigned_object"],
        ["dcim.manufacturer"] = ["slug"],
        ["dcim.modulebaytemplate"] = TemplateKey,
        ["dcim.modulebaytype"] = ["slug"],
        ["dcim.modulebay"] = ["device", "module", "name"],
        ["dcim.moduletypeprofile"] = ["name"],
        ["dcim.moduletype"] = ["manufacturer", "model"],
        ["dcim.module"] = ["device", "module_bay"],
        ["dcim.platform"] = ["slug"],
        ["dcim.powerfeed"] = ["power_panel", "name"],
        ["dcim.poweroutlettemplate"] = TemplateKey,
        ["dcim.poweroutlet"] = ComponentKey,
        ["dcim.powerpanel"] = ["site", "name"],
        ["dcim.powerporttemplate"] = TemplateKey,
        ["dcim.powerport"] = ComponentKey,
        ["dcim.rackgroup"] = ["slug"],
        ["dcim.rackreservation"] = ["rack", "units"],
        ["dcim.rackrole"] = ["slug"],
        ["dcim.racktype"] = ["manufacturer", "slug"],
        ["dcim.rack"] = ["site", "location", "name"],
        ["dcim.rearporttemplate"] = TemplateKey,
        ["dcim.rearport"] = ComponentKey,
        ["dcim.region"] = ["parent", "slug"],
        ["dcim.sitegroup"] = ["parent", "slug"],
        ["dcim.site"] = ["slug"],
        ["dcim.virtualchassis"] = ["name"],
        ["dcim.virtualdevicecontext"] = ["device", "name"],

        // extras
        ["extras.bookmark"] = ["object", "user"],
        ["extras.configcontextprofile"] = ["name"],
        ["extras.configcontext"] = ["name"],
        ["extras.configtemplate"] = ["name"],
        ["extras.customfieldchoiceset"] = ["name"],
        ["extras.customfield"] = ["name"],
        ["extras.customlink"] = ["name"],
        ["extras.eventrule"] = ["name"],
        ["extras.exporttemplate"] = ["name"],
        ["extras.imageattachment"] = ["object", "name"],
        ["extras.journalentry"] = [],
        ["extras.notificationgroup"] = ["name"],
        ["extras.notification"] = ["object", "user", "event_type"],
        ["extras.savedfilter"] = ["slug"],
        ["extras.subscription"] = ["object", "user"],
        ["extras.tableconfig"] = ["user", "object_type", "table", "name"],
        ["extras.tag"] = ["slug"],
        ["extras.webhook"] = ["name"],

        // ipam
        ["ipam.aggregate"] = ["prefix"],
        ["ipam.asnrange"] = ["slug"],
        ["ipam.asn"] = ["asn"],
        ["ipam.fhrpgroupassignment"] = ["group", "interface"],
        ["ipam.fhrpgroup"] = ["protocol", "group_id"],
        ["ipam.ipaddress"] = ["vrf", "address"],
        ["ipam.iprange"] = ["vrf", "start_address", "end_address"],
        ["ipam.prefix"] = ["vrf", "prefix"],
        ["ipam.rir"] = ["slug"],
        ["ipam.role"] = ["slug"],
        ["ipam.routetarget"] = ["name"],
        ["ipam.servicetemplate"] = ["name"],
        ["ipam.service"] = ["parent_object", "name"],
        ["ipam.vlangroup"] = ["scope", "slug"],
        ["ipam.vlantranslationpolicy"] = ["name"],
        ["ipam.vlantranslationrule"] = ["policy", "local_vid"],
        ["ipam.vlan"] = ["group", "site", "vid"],
        ["ipam.vrf"] = ["name", "rd"],

        // tenancy
        ["tenancy.contactassignment"] = ["object", "contact", "role"],
        ["tenancy.contactgroup"] = ["parent", "slug"],
        ["tenancy.contactrole"] = ["slug"],
        ["tenancy.contact"] = ["name"],
        ["tenancy.tenantgroup"] = ["parent", "slug"],
        ["tenancy.tenant"] = ["slug"],

        // users
        ["users.group"] = ["name"],
        ["users.ownergroup"] = ["name"],
        ["users.owner"] = ["name"],
        ["users.objectpermission"] = ["name"],
        ["users.user"] = ["username"],

        // virtualization
        ["virtualization.clustergroup"] = ["slug"],
        ["virtualization.clustertype"] = ["slug"],
        ["virtualization.cluster"] = ["group", "name"],
        ["virtualization.vminterface"] = ["virtual_machine", "name"],
        ["virtualization.virtualdisk"] = ["virtual_machine", "name"],
        ["virtualization.virtualmachinetype"] = ["slug"],
        ["virtualization.virtualmachine"] = ["cluster", "tenant", "name"],

        // vpn
        ["vpn.ikepolicy"] = ["name"],
        ["vpn.ikeproposal"] = ["name"],
        ["vpn.ipsecpolicy"] = ["name"],
        ["vpn.ipsecprofile"] = ["name"],
        ["vpn.ipsecproposal"] = ["name"],
        ["vpn.l2vpntermination"] = ["assigned_object"],
        ["vpn.l2vpn"] = ["slug"],
        ["vpn.tunnelgroup"] = ["slug"],
        ["vpn.tunneltermination"] = ["tunnel", "termination"],
        ["vpn.tunnel"] = ["name"],

        // wireless
        ["wireless.wirelesslangroup"] = ["parent", "slug"],
        ["wireless.wirelesslan"] = ["group", "ssid"],
        ["wireless.wirelesslink"] = ["interface_a", "interface_b"],
    };

    /// <summary>The type names the table knows.</summary>
    public static IReadOnlyCollection<string> KnownTypes => Entries.Keys;

    /// <summary>The key of a type: the table entry when the schema has all its fields, otherwise the default rule.</summary>
    public static NaturalKey For(ObjectTypeInfo type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (Entries.TryGetValue(type.Name, out string[]? fields) && fields.All(f => type.Field(f) is not null))
        {
            return new NaturalKey(type.Name, fields, fields.Length == 0 ? NaturalKeySource.None : NaturalKeySource.Table);
        }

        return Default(type);
    }

    /// <summary>
    /// The default rule: <c>slug</c>; otherwise <c>name</c> together with the first of the reference fields
    /// device, device type, module type, virtual machine, site or parent that the type has; otherwise <c>name</c>;
    /// otherwise no key.
    /// </summary>
    public static NaturalKey Default(ObjectTypeInfo type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (type.Field("slug") is not null)
        {
            return new NaturalKey(type.Name, ["slug"], NaturalKeySource.Default);
        }

        if (type.Field("name") is not null)
        {
            string? parent = DefaultParents.FirstOrDefault(p => type.Field(p) is { Kind: FieldKind.Reference });
            return new NaturalKey(type.Name, parent is null ? ["name"] : [parent, "name"], NaturalKeySource.Default);
        }

        return new NaturalKey(type.Name, [], NaturalKeySource.None);
    }
}
