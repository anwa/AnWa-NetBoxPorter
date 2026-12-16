# Export File Format

NetBoxPorter writes the objects of a NetBox instance as JSON or YAML. Both formats contain the same document; YAML is the same tree written as YAML 1.2. This file describes format version 1.

## Layout

An export is either one file or a folder:

- **One file** when `--out` ends with `.json`, `.yaml` or `.yml`. The file contains all exported object types.
- **A folder** otherwise. The folder gets one file per object type that has objects, named after the type (`dcim.site.yaml`, `ipam.prefix.yaml`, …). Every file is a complete document with its own header, so a folder can be read file by file. Files of other names in the folder are ignored.

A reader merges all documents it is given (one file, a folder, or several of each).

## Document

```yaml
format: anwa-netboxporter
formatVersion: 1
tool:
  name: AnWa NetBoxPorter
  version: 0.2.0
source:
  profile: prod
  netboxVersion: 4.7.7
exportedAt: "2026-12-16T09:30:00+00:00"
selection: [dcim.sites, dcim.devices]
filters: ["site=hq"]
objects:
  dcim.site:
    - $id: 12
      name: Headquarters
      slug: hq
      status: active
      region: {$ref: dcim.region, $id: 3, $display: Europe, slug: europe}
      tenant: null
      tags: [core, prod]
      custom_fields: {cost_center: "4711"}
```

| Key | Meaning |
|---|---|
| `format` | Always `anwa-netboxporter`. Readers refuse other values. |
| `formatVersion` | Version of this format. Readers refuse versions they do not know. |
| `tool` | Name and version of the tool that wrote the file. |
| `source.profile` | Name of the profile the data came from. The URL and the token are never written. |
| `source.netboxVersion` | NetBox version of the source. |
| `exportedAt` | Time of the export, ISO 8601 with offset. |
| `selection`, `filters` | The selection and the filters as given to the export. |
| `objects` | The objects, grouped by object type and sorted by source ID within a type. |

## Object types

An object type is named `<app>.<model>` in lower case, as NetBox names content types: `dcim.site`, `dcim.devicetype`, `ipam.ipaddress`, `virtualization.vminterface`. The endpoint that serves a type (`dcim.sites`) is only used to select what to export.

## Objects

An object contains:

- `$id`: the ID of the object in the source instance. It identifies the object within the export and links references to it. It is never written to the target.
- Every field that the target can write, taken from the writable request schema of the source instance. Read-only and computed fields (`id`, `url`, `display`, `created`, `last_updated`, counters, `_depth`, `config_context`, …) are left out.
- Fields with `null` or an empty value are written as such, so that an import can clear them.

Values:

| Field in NetBox | In the file |
|---|---|
| Text, number, boolean, date | unchanged |
| Choice (`{value, label}`) | the value only, for example `status: active` |
| Reference to another object | a reference object, see below |
| List of references | a list of reference objects |
| Tags | a list of tag slugs: `tags: [core, prod]` |
| Custom fields | a mapping of field name to value; values of object and multi-object custom fields are reference objects |
| Generic reference (`assigned_object_type` + `assigned_object_id`, `scope_type` + `scope_id`, …) | one field without the suffix holding a reference object: `assigned_object: {$ref: dcim.interface, …}`, `scope: {$ref: dcim.site, …}` |
| Cable terminations (`a_terminations`, `b_terminations`) | lists of reference objects |
| Structured values (`local_context_data`, JSON custom fields, port mappings, VLAN ID ranges) | unchanged, with nested NetBox objects replaced by reference objects |

## References

A reference never relies on the numeric ID alone, because IDs differ between instances.

```yaml
site: {$ref: dcim.site, $id: 12, $display: Headquarters, slug: hq}
device_type: {$ref: dcim.devicetype, $id: 4, $display: Precision 3460, manufacturer: {slug: dell}, slug: precision-3460}
```

| Key | Meaning |
|---|---|
| `$ref` | Object type of the target. Required. |
| `$id` | Source ID of the target. When the target is in the same export, the reference is resolved through it. |
| `$display` | Display text of the target in the source, for people reading the file. Never used to resolve. |
| other keys | The natural key of the target: the fields that identify it in any instance, for example `slug`, or `manufacturer` and `slug` for a device type. Nested parts of a key are written without `$ref`. |

An import resolves a reference in this order: an object of the same export with the same `$id`, an object in the target found by the natural key, otherwise it reports a missing dependency.

The natural key fields depend on a key table per object type. Up to version 0.2 of the tool only `slug` is written; version 0.3 adds the full natural keys. A reference without natural key fields can only be resolved within the export.

## Compatibility

- A reader accepts unknown keys in the header and ignores them.
- New optional keys do not change `formatVersion`; a change that an older reader would misread does.
- JSON and YAML documents can be mixed in one import.
