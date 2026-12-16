# Import

This document describes how NetBoxPorter plans an import. Version 0.4 builds the plan only; applying it (`--apply`) follows in version 0.5.

## Input

An import reads one or more export files (format in [file-format.md](file-format.md)) and folders. A folder contributes every `.json`, `.yaml` and `.yml` file in it; files are not searched recursively. The objects of all files are merged per type. An object (type and `$id`) may occur in several files only with the same content; otherwise the import is refused.

## Matching

Every object of the import is looked up in the target by its natural key ([natural-keys.md](natural-keys.md)):

1. The keys of all objects, and of all references that point outside the import, are collected per type.
2. For each type the candidates are read from the target with a filter on a plain key field, for example `?name=sw1&name=sw2` for devices, 50 values per request. When no key field can be filtered (all key fields are references, or a key value is empty), all objects of the type are read.
3. The keys of the candidates are computed on the target the same way an export computes them, and compared exactly with the keys of the import. A filter that matches more objects than needed does no harm.

A key that matches one target object identifies it. A key that matches several objects is an error. Objects of a type without natural key (journal entries) cannot be matched: they are always created, or skipped with `update-only`.

## Actions

| Action | When |
|---|---|
| Create (`Neu`) | The object is not in the target (`upsert`, `create-only`). |
| Update (`Ändern`) | The object exists and at least one field differs (`upsert`, `update-only`). |
| Unchanged (`Unverändert`) | The object exists and no field differs. |
| Skip (`Übersprungen`) | The object exists with `create-only`, or is missing with `update-only`. |
| Error (`Fehler`) | The object cannot be imported; the plan names the reason. |

Fields are compared after removing the source-specific parts of references (`$id`, `$display`), so a reference is equal when its target has the same key. Lists are compared without order, because NetBox returns sets of references, tags and object types in an order of its own. Numbers are compared by value (`1.0` equals `1`). Custom fields are compared one by one, and only those in the import; custom fields that exist only in the target are left alone. Fields that the target does not know are reported once and ignored.

## References and errors

For an object that is created, all its references are checked; for an object that is updated, the references in its changed fields. A reference is resolved:

1. against the import, by type and `$id`: the referenced object is created or updated in the same import, or exists;
2. otherwise against the target, by the natural key in the reference.

It is an error when the referenced object is found in neither, when its key matches several target objects, when its type is unknown in the target, when the reference has no key (`{$ref, $id}` only), or when the referenced import object is not created (skipped with `update-only`, or failed). Errors pass on: an object that refers to an object with an error has an error too.

## Order and cycles

Objects that are created or updated form a graph: an object depends on every import object it refers to that is created or updated. The plan orders them so that each object comes after the objects it depends on (topological sort); independent objects keep the order of the import (by type, then by source ID).

A cycle is broken by leaving one reference field out when the object is created and setting it in a second step. Only optional fields that are not part of the natural key can be deferred. On each cycle, the fields `primary_ip4`, `primary_ip6`, `oob_ip` and `primary_mac_address` are deferred first, because NetBox accepts them only after the address belongs to the object; otherwise the first optional field by name. A cycle without an optional field is an error for all its objects.

An object also waits for the update of an object it refers to. Example: a new device whose primary IP is an existing address that the import moves to one of the device's new interfaces. The device is created first without `primary_ip4`, then its interfaces, then the address is updated, and `primary_ip4` is set in the second step.

## Known limits

- Components that NetBox creates automatically from a device type (interfaces, ports, bays) are planned as new objects. Matching them with the created components is part of version 0.5.
- The plan is computed from the state of the target when it is made. Changes in the target between plan and apply are not seen.
