## How do you move data from one NetBox to another?

Do you want to take devices from a test system into production, merge two instances or move a site to a new NetBox? The objects have different IDs in every instance. AnWa NetBoxPorter reads them through the REST API, writes them to JSON or YAML files and imports these files into another NetBox. References are stored as natural keys, for example a site by its slug. That is why an export fits any instance. You see every change before the import.

## What it does

**Connecting**

- **Connection profiles:** One profile with address and token for each NetBox. The same profile can be source and target.
- **Connection test:** Shows the NetBox version, installed plugins, the user, the user's groups and the directly assigned permissions.
- **Secure access:** Tokens are stored encrypted, both legacy and v2 tokens. You can add the certificate of your own certificate authority. For test systems you can switch the check off.

**Exporting**

- **Choosing object types:** The tree is ordered like the NetBox menu or like the API. You select whole areas or single types.
- **Filters:** The same filters as in the NetBox API, for all selected types or for just one.
- **Dependencies:** If you like, everything that the selection refers to comes along, for devices for example site, device type and manufacturer.
- **JSON or YAML:** As one file, or as a folder with one file for each object type.

**Importing**

- **Plan without writing:** Shows for every object whether it is created, updated or skipped or has an error, and for updates every field with its old and new value.
- **Three modes:** Create new and update existing objects, only create new ones, or only update existing ones.
- **Selection:** You choose object types and single objects. New objects that one of them needs are added automatically.
- **The right order:** Every object comes after the ones it refers to. Circular references, such as the primary IP address of a device, are set in a second step.
- **No duplicate components:** Interfaces and other parts that NetBox creates from the device type are adjusted instead of being created a second time.
- **Bulk requests:** Many objects go to NetBox in one request. If NetBox rejects it, the program repeats the objects one by one, so that only the rejected ones fail.
- **Result and log:** For every object you see what happened and which ID it has in the target. The log can be saved as JSON.

**Command line**

- **`netbox-porter`** manages and tests profiles, exports, plans and imports, in scripts too: with JSON output, fixed exit codes and, if you want, without a confirmation prompt. Without `--apply`, an import writes nothing.
- **Endpoints and schema:** Lists the exportable endpoints of an instance and saves its API schema.
- **Shared profiles:** The Windows application and the command line use the same profiles and settings. Single objects can only be selected in the Windows application.

**Also included**

- **German and English**, switchable in the program, for the windows and the command line.
- **Manual in the program:** F1 opens the matching topic, with a full-text search.
- **Light and dark mode**, or following the Windows setting.

## Getting started

1. Download the setup and start it. You need Windows 10 or 11 (x64) and administrator rights; .NET is included. The setup is not signed, so Windows warns about an unknown publisher. Compare the checksum on this page.
2. Create an API token in each NetBox. Read permission is enough for the export; the import needs write permission for the imported object types.
3. Create a profile for the source and one for the target, and test the connection.
4. Export from the source, load the file for the target, create the plan, check it and apply it.

The program starts in German. The language button in the title bar switches to English, also for the command line.

On the command line it looks like this:

```text
netbox-porter export -p prod -s dcim.devices,dcim.interfaces -f site=berlin --with-dependencies -o berlin.yaml
netbox-porter import -p lab -i berlin.yaml --details
netbox-porter import -p lab -i berlin.yaml --apply
```

A newer version replaces the installed one and keeps your profiles and settings.

## Data and network

- Profiles and settings are stored in `%APPDATA%\AnWa\NetBoxPorter`, cached API schemas in `%LOCALAPPDATA%\AnWa\NetBoxPorter`. Both are kept when you uninstall the program.
- The tokens are encrypted with Windows. Only your user on this computer can read them. They never appear in export files, logs or error messages.
- The program connects only to the NetBox instances in your profiles. Links open in your browser.
- Export files contain what is in the objects, including comments and contact data. Take care when you pass them on.

## Limits

- Source and target need NetBox 4.5 or newer. Plugin data is not transferred.
- Nothing is ever deleted in the target, not even objects that are missing in the export.
- The program cannot undo an import. The change log of NetBox shows what was changed.
- An object that was renamed in the target counts as new.
- Files such as device type images and image attachments, and API tokens, are not exported.
- NetBox checks required fields and choices only when writing; the plan does not.
