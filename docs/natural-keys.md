# Natural Keys

A natural key is the set of fields that identifies an object in any NetBox instance. NetBoxPorter writes it into every reference (see [file-format.md](file-format.md)), and an import uses it to find the object in the target.

## Rules

- The key of each NetBox object type is taken from the table below. It follows the uniqueness constraints of NetBox 4.7; where NetBox enforces none, it uses the fields that identify an object in practice.
- A key field that is a reference holds the key of its target without `$ref`, for example `device: {site: {slug: hq}, tenant: null, name: sw1}`. A generic reference in a key keeps `$ref`, because its type varies.
- A key field may be `null`: a device without tenant, a prefix without VRF, a region without parent. `null` is part of the key and means "none".
- When the target of a key field has no key itself, the field holds `{$id: <source ID>}`; such a reference can only be resolved within the export.
- A type that is not in the table, or whose table fields are missing in the schema of the instance, gets a default key: `slug` if the type has one; otherwise `name` together with the first reference among `device`, `device_type`, `module_type`, `virtual_machine`, `site` and `parent`; otherwise `name` alone. A type without any of these fields has no key.
- Journal entries have no natural key. References to them carry only `$ref`, `$id` and `$display`.
- Keys are read from the exported objects where possible. Targets outside the export are read by ID with only their key fields (`?id=…&fields=…`), in batches of 100.

## circuits

| Type | Key |
|---|---|
| `circuits.circuit` | `provider`, `cid` |
| `circuits.circuitgroup` | `slug` |
| `circuits.circuitgroupassignment` | `group`, `member` |
| `circuits.circuittermination` | `circuit`, `term_side` |
| `circuits.circuittype` | `slug` |
| `circuits.provider` | `slug` |
| `circuits.provideraccount` | `provider`, `account` |
| `circuits.providernetwork` | `provider`, `name` |
| `circuits.virtualcircuit` | `provider_network`, `cid` |
| `circuits.virtualcircuittermination` | `virtual_circuit`, `interface` |
| `circuits.virtualcircuittype` | `slug` |

## core

| Type | Key |
|---|---|
| `core.datasource` | `name` |

## dcim

| Type | Key |
|---|---|
| `dcim.cable` | `a_terminations`, `b_terminations` |
| `dcim.cablebundle` | `name` |
| `dcim.consoleport` | `device`, `name` |
| `dcim.consoleporttemplate` | `device_type`, `module_type`, `name` |
| `dcim.consoleserverport` | `device`, `name` |
| `dcim.consoleserverporttemplate` | `device_type`, `module_type`, `name` |
| `dcim.coolingfeed` | `cooling_source`, `name` |
| `dcim.coolingintake` | `device`, `name` |
| `dcim.coolingintaketemplate` | `device_type`, `module_type`, `name` |
| `dcim.coolingoutflow` | `device`, `name` |
| `dcim.coolingoutflowtemplate` | `device_type`, `module_type`, `name` |
| `dcim.coolingsource` | `site`, `name` |
| `dcim.device` | `site`, `tenant`, `name` |
| `dcim.devicebay` | `device`, `name` |
| `dcim.devicebaytemplate` | `device_type`, `name` |
| `dcim.devicerole` | `slug` |
| `dcim.devicetype` | `manufacturer`, `slug` |
| `dcim.frontport` | `device`, `name` |
| `dcim.frontporttemplate` | `device_type`, `module_type`, `name` |
| `dcim.interface` | `device`, `name` |
| `dcim.interfacetemplate` | `device_type`, `module_type`, `name` |
| `dcim.inventoryitem` | `device`, `parent`, `name` |
| `dcim.inventoryitemrole` | `slug` |
| `dcim.inventoryitemtemplate` | `device_type`, `parent`, `name` |
| `dcim.location` | `site`, `parent`, `slug` |
| `dcim.macaddress` | `mac_address`, `assigned_object` |
| `dcim.manufacturer` | `slug` |
| `dcim.module` | `device`, `module_bay` |
| `dcim.modulebay` | `device`, `module`, `name` |
| `dcim.modulebaytemplate` | `device_type`, `module_type`, `name` |
| `dcim.modulebaytype` | `slug` |
| `dcim.moduletype` | `manufacturer`, `model` |
| `dcim.moduletypeprofile` | `name` |
| `dcim.platform` | `slug` |
| `dcim.powerfeed` | `power_panel`, `name` |
| `dcim.poweroutlet` | `device`, `name` |
| `dcim.poweroutlettemplate` | `device_type`, `module_type`, `name` |
| `dcim.powerpanel` | `site`, `name` |
| `dcim.powerport` | `device`, `name` |
| `dcim.powerporttemplate` | `device_type`, `module_type`, `name` |
| `dcim.rack` | `site`, `location`, `name` |
| `dcim.rackgroup` | `slug` |
| `dcim.rackreservation` | `rack`, `units` |
| `dcim.rackrole` | `slug` |
| `dcim.racktype` | `manufacturer`, `slug` |
| `dcim.rearport` | `device`, `name` |
| `dcim.rearporttemplate` | `device_type`, `module_type`, `name` |
| `dcim.region` | `parent`, `slug` |
| `dcim.site` | `slug` |
| `dcim.sitegroup` | `parent`, `slug` |
| `dcim.virtualchassis` | `name` |
| `dcim.virtualdevicecontext` | `device`, `name` |

## extras

| Type | Key |
|---|---|
| `extras.bookmark` | `object`, `user` |
| `extras.configcontext` | `name` |
| `extras.configcontextprofile` | `name` |
| `extras.configtemplate` | `name` |
| `extras.customfield` | `name` |
| `extras.customfieldchoiceset` | `name` |
| `extras.customlink` | `name` |
| `extras.eventrule` | `name` |
| `extras.exporttemplate` | `name` |
| `extras.imageattachment` | `object`, `name` |
| `extras.journalentry` | none |
| `extras.notification` | `object`, `user`, `event_type` |
| `extras.notificationgroup` | `name` |
| `extras.savedfilter` | `slug` |
| `extras.subscription` | `object`, `user` |
| `extras.tableconfig` | `user`, `object_type`, `table`, `name` |
| `extras.tag` | `slug` |
| `extras.webhook` | `name` |

## ipam

| Type | Key |
|---|---|
| `ipam.aggregate` | `prefix` |
| `ipam.asn` | `asn` |
| `ipam.asnrange` | `slug` |
| `ipam.fhrpgroup` | `protocol`, `group_id` |
| `ipam.fhrpgroupassignment` | `group`, `interface` |
| `ipam.ipaddress` | `vrf`, `address` |
| `ipam.iprange` | `vrf`, `start_address`, `end_address` |
| `ipam.prefix` | `vrf`, `prefix` |
| `ipam.rir` | `slug` |
| `ipam.role` | `slug` |
| `ipam.routetarget` | `name` |
| `ipam.service` | `parent_object`, `name` |
| `ipam.servicetemplate` | `name` |
| `ipam.vlan` | `group`, `site`, `vid` |
| `ipam.vlangroup` | `scope`, `slug` |
| `ipam.vlantranslationpolicy` | `name` |
| `ipam.vlantranslationrule` | `policy`, `local_vid` |
| `ipam.vrf` | `name`, `rd` |

## tenancy

| Type | Key |
|---|---|
| `tenancy.contact` | `name` |
| `tenancy.contactassignment` | `object`, `contact`, `role` |
| `tenancy.contactgroup` | `parent`, `slug` |
| `tenancy.contactrole` | `slug` |
| `tenancy.tenant` | `slug` |
| `tenancy.tenantgroup` | `parent`, `slug` |

## users

| Type | Key |
|---|---|
| `users.group` | `name` |
| `users.objectpermission` | `name` |
| `users.owner` | `name` |
| `users.ownergroup` | `name` |
| `users.user` | `username` |

## virtualization

| Type | Key |
|---|---|
| `virtualization.cluster` | `group`, `name` |
| `virtualization.clustergroup` | `slug` |
| `virtualization.clustertype` | `slug` |
| `virtualization.virtualdisk` | `virtual_machine`, `name` |
| `virtualization.virtualmachine` | `cluster`, `tenant`, `name` |
| `virtualization.virtualmachinetype` | `slug` |
| `virtualization.vminterface` | `virtual_machine`, `name` |

## vpn

| Type | Key |
|---|---|
| `vpn.ikepolicy` | `name` |
| `vpn.ikeproposal` | `name` |
| `vpn.ipsecpolicy` | `name` |
| `vpn.ipsecprofile` | `name` |
| `vpn.ipsecproposal` | `name` |
| `vpn.l2vpn` | `slug` |
| `vpn.l2vpntermination` | `assigned_object` |
| `vpn.tunnel` | `name` |
| `vpn.tunnelgroup` | `slug` |
| `vpn.tunneltermination` | `tunnel`, `termination` |

## wireless

| Type | Key |
|---|---|
| `wireless.wirelesslan` | `group`, `ssid` |
| `wireless.wirelesslangroup` | `parent`, `slug` |
| `wireless.wirelesslink` | `interface_a`, `interface_b` |
