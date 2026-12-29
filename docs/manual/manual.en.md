# Manual AnWa NetBoxPorter

AnWa NetBoxPorter transfers data between NetBox instances. It reads objects through the REST API of NetBox, writes them to JSON or YAML files and imports these files into another NetBox.

In the files, references between objects are not numeric IDs but natural keys: a site by its slug, a device by site, tenant and name, an interface by device and name. IDs differ in every instance, the keys do not. That is why an export can be imported into any instance.

> An import changes the target NetBox, and NetBoxPorter cannot undo it. Back up the database of the target before a large import and check the plan. Nothing is ever deleted in the target.

## Contents

- [Installation](#installation)
- [How it works](#how-it-works)
- [Windows and operation](#windows-and-operation)
- [Connection profiles](#connection-profiles)
- [Exporting](#exporting)
- [Importing](#importing)
- [What is changed and deleted](#what-is-changed-and-deleted)
- [Command line](#command-line)
- [Data and settings](#data-and-settings)
- [Limits](#limits)
- [When something does not work](#when-something-does-not-work)

## Installation

Download `AnWaNetBoxPorter-Setup-X.Y.Z.msi` from the [releases](https://github.com/anwa/AnWa-NetBoxPorter/releases/latest) and run it. The program runs on Windows 10 and 11 (x64) and includes .NET. The setup installs for all users of the computer, so Windows asks for administrator rights.

It installs the Windows application with an entry in the Start menu and the [command line](#command-line). A newer version replaces the installed one. Profiles and settings are kept, also when you uninstall the program.

## How it works

1. Create a [connection profile](#connection-profiles) for each NetBox instance and test the connection.
2. In the source, [export](#exporting): select object types, filter if needed and take the dependencies along.
3. In the target, [import](#importing): load the export file, create the plan, check it and apply it.

All of this also works on the [command line](#command-line). The application and the command line use the same profiles.

## Windows and operation

![Main window with two profiles and a successful connection test](images/main.en.png)

The main window shows the profiles on the left and the selected profile with the connection test on the right. The title bar has four buttons:

- The theme switches between the Windows setting, light and dark. The Windows setting is the default.
- The language switches between German and English, also for the command line. German is the default. Export and import windows must be closed first.
- The question mark opens this manual.
- The info symbol shows version, folders and license.

Theme and language are saved.

`F1` opens the manual in every window, also in dialogs, at the topic of the field that has the input focus. In the manual, `Ctrl+F` goes to the search, `Alt+Left` goes back after a link and `Esc` closes the window. The search finds topics that contain all words you enter.

## Connection profiles

A profile describes one NetBox instance: its address, the API token and the kind of connection. The same profile can be the source of an export and the target of an import.

- **New** creates a profile.
- **Edit** or a double-click changes the selected profile.
- **Remove** deletes the profile with its stored token after a question. This cannot be undone; the NetBox itself is not touched.

### Create and change a profile

![Dialog that creates a profile](images/profile.en.png)

| Field | Meaning |
|---|---|
| **Name** | Unique name of letters, digits, dot, hyphen and underscore |
| **Base URL** | For example `https://netbox.example.com`; an `/api` at the end is removed |
| **API token** | Legacy token (40 characters) or v2 token (`nbt_…`); the format is detected |
| **Do not verify the TLS certificate (test systems only)** | Switches the check of the certificate off; it is on by default |
| **Own CA certificate (optional, PEM or DER)** | Certificate of your own certificate authority that the program shall trust |
| **Timeout in seconds (optional, default 30)** | Waiting time per request, 1 to 3600 seconds |

When you edit a profile, an empty token field keeps the stored token.

For an export, a token with read permission is enough. An import needs write permission for the imported object types. The token is stored encrypted and never appears in export files, logs or error messages.

> With unencrypted `http://`, token and data cross the network in plain text. Without the certificate check, another server can pretend to be your NetBox. Both are allowed but meant for test systems only; the program warns about them.

### Test the connection

**Test connection** reads the version of the NetBox, the installed plugins, the user of the token, the groups of the user and the directly assigned permissions. The test changes nothing. NetBox 4.5 or newer is required.

The API does not reveal whether the user is a superuser or whether the token may write. So a passed test does not mean that an import has all permissions.

## Exporting

![Export window with selected object types, a filter and the result](images/export.en.png)

**Export …** in the main window opens the export with the selected profile as the source. Select the object types on the left, filter, format and target on the right, and start with **Export**. An export only reads; it changes nothing in the NetBox.

The export runs in the background. **Cancel** stops it without writing a file. Afterwards the window shows the number of objects per type, how many of them were added as dependencies, and the warnings.

### Select object types

The tree of object types on the left has two views:

- **NetBox menu** orders them like the menu of the NetBox web interface. What the menu does not know is under **Other**.
- **API** orders them by the apps of the REST API (`dcim`, `ipam`, …) and their endpoints.

The ticks stay when you switch, and the view is saved. A tick at a menu, a group or an app selects all object types below it. Personal data such as bookmarks or notifications can only be selected on their own. API tokens, plugin endpoints and endpoints that can only be read are not in the list.

The list comes from the API schema of the instance, which is cached per NetBox version. **Reload schema** fetches it again, **Clear selection** removes all ticks.

### Filters

One filter per line, with the same names as in the API of NetBox. Without a filter, all objects of the selected types are exported.

- `site=hq` applies to all selected endpoints that know this filter.
- `dcim.devices:status=active` applies to one endpoint only.

> Endpoints that do not know a filter are exported without it; the program reports this as a warning. If no selected endpoint knows the filter, this is an error.

### Dependencies

**Export dependencies too (all objects that the selection refers to)** also takes the objects along that these refer to in turn. For devices these are for example the site, its region, the device type and its manufacturer. The option is off by default.

Without this option, the file contains only the keys of the objects that are referred to. The import then finds them only if they already exist in the target. Users, groups and permissions are never added as dependencies; select them explicitly if you need them.

### Format and target

Choose **YAML** or **JSON** and **One file** or **Folder, one file per type**. YAML and one file are the default.

At its start, the file names the program and NetBox version, profile name, time, selection and filters, but never the address or the token. What the objects contain, for example comments and contact data, is in the file as well.

> An existing target file is overwritten without a question if you typed the path. In a target folder, files of other object types from earlier exports stay; use an empty folder for every export, otherwise the import reads them, too.

## Importing

![Import window with a plan in which objects are new and updated](images/import-plan.en.png)

**Import …** in the main window opens the import with the selected profile as the target. The import has three steps: load the export file, create the plan, apply the plan. Only the last step writes to the NetBox.

### Load the export file

At the top, choose an export file with **File …** or a folder with **Folder …**. From a folder, all `.json`, `.yaml` and `.yml` files are read. The choice is loaded at once; a path that you changed by hand is loaded with **Load**.

Below the path you then see how many files and objects were loaded and from which profile and NetBox version they come.

### Object types for the import

The left side shows the object types of the loaded files with the number of their objects, ordered by the NetBox menu or by the API as in the [export](#select-object-types). Only ticked types are planned; at the start all are ticked. **All** and **None** set or remove all ticks.

> If an object refers to an object of a type that is not selected, that object is only looked up in the target. If it is missing there, the object is an error in the plan.

### Mode

| Mode | Object is missing in the target | Object already exists |
|---|---|---|
| **Create new and update existing ones** | create | update differing fields |
| **Only create new ones** | create | skip |
| **Only update existing ones** | skip | update differing fields |

The first mode is the default. It overwrites every field in the target that differs from the export. If existing objects shall stay as they are, choose **Only create new ones**.

Every object is looked up in the target by its natural key. An object that was renamed in the target therefore counts as new.

### Create and read the plan

**Create plan** compares the selected objects with the target and changes nothing. For every object the table shows:

- **Step**: the order. Every object comes after the objects it refers to.
- **Action**: **New**, **Update**, **Unchanged**, **Skipped** or **Error**.
- **Type** and **Object**.
- **Details**: the changed fields with the old and the new value, for example `status: planned → active`, and the error messages.

**Show** filters the table: **New, update and errors**, **Errors only** or **All objects**.

If objects refer to each other in a circle, for example a device to its primary IP address and this address to an interface of the device, the field is set in a second step.

A change of file, object types or mode discards the plan. It shows the target at the time when it was created; create it again if something has changed there since.

### Select objects

Every object that would be created or updated has a tick in the column **Import**; at the start all are set. **Import all** and **Import none** set or remove all of them.

A new object needs the new objects it refers to. Therefore:

- Ticking an object also ticks the new objects it needs.
- Unticking a new object also unticks the objects that need it.

Above the table you see how many objects are selected and which others were changed with them.

### Apply the plan

**Apply** writes the selected objects to the target after a question.

> This cannot be undone. The change log of NetBox shows afterwards which fields NetBoxPorter has changed.

If the plan has errors, the button is disabled. With **If the plan has errors, import the objects without errors anyway**, the objects with errors are left out and all others are imported. The option is off by default.

- Objects of the same kind go together in one request. If NetBox rejects it, its objects are repeated one by one, so that only the rejected ones fail.
- Components that NetBox creates from the device type together with a device are not created twice but adjusted.
- If NetBox rejects an object, the objects that depend on it fail, too; all others are imported anyway.
- **Cancel** stops before the next request. What has been written until then stays in the target.

### Result and log

![Result of an import with the IDs of the created objects](images/import-result.en.png)

After the import, the same table shows the result of every object and its ID in the target. **Save log …** writes the result as a JSON file; this is only possible while the window is open.

An import can be repeated: objects that were already written are found and are then unchanged.

## What is changed and deleted

| Action | Effect |
|---|---|
| Test the connection, export, create a plan | Only reads; no NetBox is changed |
| Apply a plan | Creates objects in the target and overwrites differing fields; cannot be undone |
| Export to an existing file | Overwrites the file |
| Remove a profile | Deletes the profile and its token on this computer; cannot be undone |

NetBoxPorter never deletes an object in NetBox, not even one that is missing in the export.

## Command line

The setup adds `netbox-porter` to the system path; the command is available in every newly opened terminal. `netbox-porter --help` and `netbox-porter import --help` show the options.

### Example

```text
netbox-porter profile add --name prod --url https://netbox.example.com
netbox-porter profile add --name lab --url https://netbox-lab.example.com
netbox-porter profile test lab

netbox-porter export -p prod -s dcim.devices,dcim.interfaces -f site=hq --with-dependencies -o hq.yaml

netbox-porter import -p lab -i hq.yaml --details
netbox-porter import -p lab -i hq.yaml --apply --log hq-import.json
```

`profile add` asks for the token with hidden input. Do not pass it with `--token`, because it then ends up in the shell history. For scripts there is `--token-stdin`.

### Commands

| Command | Purpose |
|---|---|
| `profile list`, `add`, `edit`, `remove`, `test` | Manage and test profiles |
| `endpoints` | List the exportable endpoints of an instance |
| `schema` | Save the API schema of an instance to a file |
| `export` | Export objects |
| `import` | Show the plan; carry it out with `--apply` |
| `language` | Show the language or save it with `language en` and `language de`, also for the Windows application |

- Without `--apply`, `import` writes nothing. With `--apply` it asks first; `--yes` switches the question off.
- `--skip-errors` imports the objects without errors, even if the plan has errors.
- The command line always applies the whole plan; only the window can select single objects.
- `--json` writes the result as JSON.
- `--language en` applies to one call only.

### Exit codes

| Code | Meaning |
|---|---|
| 0 | Success |
| 1 | Unexpected error |
| 2 | Invalid input: option, profile, value, endpoint, filter or a file that cannot be written |
| 3 | NetBox cannot be used: no connection, TLS, timeout, token rejected, version too old |
| 4 | The import plan contains errors |
| 5 | An import with `--apply` failed for some objects or was cancelled |

## Data and settings

| What | Where |
|---|---|
| Profiles, theme, language | `%APPDATA%\AnWa\NetBoxPorter\settings.json` |
| Cached API schemas | `%LOCALAPPDATA%\AnWa\NetBoxPorter` |

The about window shows the exact paths. The token is encrypted with Windows (DPAPI) for the signed-in user: only this user on this computer can decrypt it. If you copy the file to another computer, enter the tokens there again.

The environment variable `ANWA_NETBOXPORTER_DATA` replaces both places with one folder of your own, for example to try something without the real profiles. It applies to the application and the command line. The tokens are encrypted there, too.

## Limits

- Plugin endpoints are ignored; the connection test reports installed plugins as a note.
- Files such as pictures of device types and image attachments are not exported.
- API tokens are never exported.
- NetBox checks choices and required fields only when writing, the plan does not.

## When something does not work

Messages name the reason. **Test connection** in the main window shows first whether the NetBox can be reached and accepts the token.

### An object is an error in the plan

Usually an object that it refers to is missing in the export and in the target, or its key matches several objects in the target. The details name the reason. Export again with [dependencies](#dependencies) or tick the missing object type in the import.

### A field is not transferred

Fields that the target does not know, for example from a newer NetBox version, are reported once as a warning in the plan and left out.

### The stored token cannot be decrypted

The settings file comes from another Windows user or computer. Edit the profile and enter the token again.

### The TLS certificate is not trusted

If your NetBox uses a certificate of your own certificate authority, enter the certificate of that authority in the [profile](#create-and-change-a-profile). Switching the check off is meant for test systems only.
