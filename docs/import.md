# Import

This document describes how NetBoxPorter plans an import and how it applies the plan (`--apply`, "Übernehmen").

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

## Applying the plan

The objects to create or update are written in the order of the plan:

- A new object is created with all its fields except the deferred ones (`POST`). An existing object gets only its changed fields (`PATCH`); of the custom fields only the changed ones are sent, because NetBox keeps the others.
- References become the IDs of the target: an object of the import by the ID it got or already had, any other object by its natural key as found while planning. Generic references are written as `<name>_type` and `<name>_id`, cable terminations as `{object_type, object_id}`, tags as tag IDs.
- After all objects, the deferred fields are set (`PATCH`), for every object whose first step succeeded.

### Bulk requests

Consecutive objects of the plan with the same type and the same action (create or update) are written with one request, a `POST` or `PATCH` of a list, as long as none of them refers to another one in the same request and the batch size (default 50) is not reached. Updates in a list carry the `id` of each object. NetBox writes such a request in one transaction: all objects or none. When it rejects the request, nothing was written, and the objects are written one by one; only the objects that NetBox rejects then fail. The deferred fields of the second step are set the same way, per type.

The result counts the write requests, the bulk requests among them and the rejected bulk requests that were repeated object by object.

### Components created from templates

When NetBox creates a device or a module, it also creates the components defined in its device type or module type: console ports, console server ports, power ports, power outlets, interfaces, front ports, rear ports, device bays, module bays and inventory items. The plan cannot know them in advance and lists the components of the import as new, with a note.

Before such a component of a device or module that this import created is created, the target is searched for a component of the same type with the same device and name; the components of a device are read once per type. If there is exactly one, it is updated with all imported fields instead of being created again, and the result marks it as taken over ("Von NetBox aus der Vorlage angelegt").

### Selection

In the import window, the object types of the loaded files are checked first: only checked types are planned, and a reference to an object of an unchecked type is resolved in the target only. Then every object that the plan creates or updates can be selected or deselected; all of them are selected at first. Objects that are not selected are not written and are reported as skipped with "Nicht ausgewählt". An object refers to new objects of the import by their ID in the target, which only exists once they are created, so the selection keeps them together: selecting an object also selects the new objects it refers to (also in fields of the second step), and deselecting a new object also deselects every object that refers to it. Objects that already exist in the target are referred to by their existing ID and are not affected. The command line always writes all objects of the plan.

### Errors

- When NetBox rejects a request (validation error, missing permission), the object fails with NetBox's message. Objects that refer to it and are not yet written fail with "Hängt von … ab"; the import continues with all other objects. A deferred field that cannot be set marks the object as failed although it exists.
- A lost connection or a rejected token (HTTP 401) stops the import. Whether the object of the interrupted request was written is unknown; all later objects are reported as not run.
- Cancelling (Ctrl+C, "Abbrechen") stops before the next request.
- A failed import can be repeated with the same files: objects already written are now found and unchanged.

## Result log

`--log <file>` and "Protokoll speichern …" write the result of an import as a JSON document:

```json
{
  "format": "anwa-netboxporter-result",
  "formatVersion": 1,
  "tool": {"name": "AnWa NetBoxPorter", "version": "0.6.0"},
  "target": {"profile": "lab", "netboxVersion": "4.7.7"},
  "startedAt": "2026-12-16T10:00:00+01:00",
  "finishedAt": "2026-12-16T10:00:04+01:00",
  "mode": "upsert",
  "files": [{"path": "C:\\export\\hq.yaml", "profile": "prod", "netboxVersion": "4.7.7", "exportedAt": "…", "objects": 338}],
  "batchSize": 50,
  "requests": {"total": 9, "bulk": 2, "fallbacks": 1},
  "cancelled": false,
  "abortReason": null,
  "counts": {"created": 5, "updated": 3, "unchanged": 12, "skipped": 0, "failed": 1, "notRun": 0},
  "warnings": [],
  "entries": [
    {"step": 1, "type": "dcim.interface", "sourceId": 2, "label": "hq / sw1 / eth1", "planned": "update", "outcome": "updated",
     "targetId": 1567, "adopted": false, "notSelected": false, "changes": [{"field": "description", "old": "", "new": "Server"}], "deferred": [], "messages": []}
  ]
}
```

`planned` is the action of the plan (`create`, `update`, `unchanged`, `skip`, `error`), `outcome` what happened (`created`, `updated`, `unchanged`, `skipped`, `failed`, `notRun`). `adopted` marks components that NetBox had created from a template, `notSelected` objects that were deselected in the import window. The entries are in the order of the plan. The log contains the profile name, never the URL or the token.

## Known limits

- The plan is computed from the state of the target when it is made, and applied right after it. Changes in the target in between are not seen.
- Choice values and required fields are checked by NetBox when the object is written, not by the plan.
