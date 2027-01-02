# CapFrameX 2.0: review of the routes

The review rule 8 of the Windows service plan (section 4) asks for. First written on 2026-12-25 for W4, against `release/2.0.0` at `8c560835`.

**The question asked of every route:** what does it let a program of the user have done that it could not do itself? Whoever has the token is such a program. On Windows it
speaks to an administrator, on Linux to the user himself, so what is written here is about Windows. The routes are the same.

**How it is kept.** `RouteReviewTests` compares this file with what the hosts serve. A route that is missing here fails it, and so does a field of a request that can
name something: a text, an id, a list of them, a document, the number of a process. Numbers, dates and switches are not listed. Whoever adds one answers the question first, writes the
row, and says in the commit what the answer was.

The numbers in the last column are the rules of section 4:

| Rule | In short | Enforced in |
|---|---|---|
| 1 | no path of a program, DLL, driver or script | no request has a field for one; `ServiceTask`, `PresentMonLauncher`, `DesktopProgram` and the hook take theirs from the program's folder |
| 2 | files of the data folders only; a capture goes to the recycle bin, and only one the index knows | `IUserFileAccess.Read` (one way to write a path), `RecordIndex.Follows`, `RecordStore`, `WindowsFileTrash` |
| 3 | no data folder in Windows, among programs or in another user's profile | `WindowsUserFileAccess.WhyNoDataFolder`, asked by `SettingsValidator` |
| 4 | nothing general: no "run", no registry, no register or port of the hardware | there is no such route; the sensors' readers are asked by sensor |
| 5 | only a process the service found itself | `CaptureProcessList.PinAsync` |
| 6 | `127.0.0.1`, own `Host`, own `Origin`, the token | `LocalApiGuardMiddleware`, before every route |
| 7 | the token's file | `SessionTokenStore`, `WindowsSecretFileWriter`; no route answers with it |
| 9 | the user's files with the user's rights | `UserFiles`; a test finds code that goes past it |

Rule 6 holds for all of them, tried on each one: without a token, with a wrong one, with a foreign `Host`, with a foreign `Origin` (`EveryRouteTests`). It is in the last column
all the same, so that a row without it stands out.

## The service itself

| Route | What it has the service do | What it can name | Rules |
|---|---|---|---|
| `GET /api/Health` | says that it is there | - | 6 |
| `GET /api/capabilities` | says what works on this PC, and why something does not | - | 6 |
| `GET /api/app/version` | says its version | - | 6 |
| `GET /api/app/paths` | says where its folders are; every program of the user can look them up | - | 6 |
| `GET /api/app/system` | says whether resizable BAR, hardware scheduling and the game mode are on, which every program of the user can look up; reads that once | - | 6 |
| `GET /api/app/autostart` | says whether it starts with Windows | - | 6 |
| `PUT /api/app/autostart` | switches the trigger of its own scheduled task. The task's program is the one that asks, and it is refused where the user could replace that | yes or no | 1, 4, 6 |
| `POST /api/app/shutdown` | ends the service in order: a running capture is stored. Any program of the user may do that, as it may end the window. The next start needs no prompt | - | 6, 9 |
| `GET /api/events` | sends its news. The token may stand in the address here, which no log keeps (`TokenRedaction`) | - | 6, 7 |
| `GET /api/stream` | the same for live values, as a WebSocket. A message names a topic out of a fixed list; 64 KB at most | - | 4, 6, 7 |

## Updates

The one thing here that is run with administrator rights and comes from outside. A request names a version of the update server's list and nothing else. What is run has to have that
server's checksum, the signature of CapFrameX' publisher and the version it was announced as, and lies in a folder only administrators can change (`WindowsUpdateInstaller`). So a
program of the user that asks can have CapFrameX brought up to date, which is no harm. **An older version it cannot have**: that setup is started with the user's rights, so Windows asks
him. The arguments of the setup are fixed here; those the list names for 1.x are not read.

| Route | What it has the service do | What it can name | Rules |
|---|---|---|---|
| `GET /api/updates` | says how it stands, and asks nobody | - | 6 |
| `POST /api/updates/check` | reads the list of releases of `updates.capframex.com`, whose address is in the program. It sends nothing about the PC or the user, and follows nobody elsewhere | - | 4, 6 |
| `POST /api/updates/download` | fetches a setup from the same server into that folder and checks it | a version of the list | 1, 4, 6 |
| `DELETE /api/updates/download` | stops that and removes what has come | - | 6 |
| `POST /api/updates/install` | checks the setup once more and runs it. It ends the service in order, as `POST /api/app/shutdown` does. Refused while a capture runs | the version that was fetched | 1, 4, 6 |

## Crash reports

What is left of an end with an error lies in the log folder, which every program of the user can read. It goes to `updates.capframex.com`, whose address is in the program, and only when
it is asked for by its id. So a program of the user could have the service send what the user has not read. It could send the same file itself, and the server gives nothing back.

| Route | What it has the service do | What it can name | Rules |
|---|---|---|---|
| `GET /api/crash-report` | says what is in the report that waits for an answer | - | 6, 9 |
| `POST /api/crash-report/{id:guid}/send` | sends it, and removes it once it has arrived | its id, and what the user says to it: text that goes nowhere but into the report | 4, 6, 9 |
| `DELETE /api/crash-report/{id:guid}` | removes it. One file of a fixed name, and only while it is the report of that id | its id | 6, 9 |

## Settings

| Route | What it has the service do | What it can name | Rules |
|---|---|---|---|
| `GET /api/settings` | says them | - | 6 |
| `GET /api/settings/defaults` | says what a new installation has | - | 6 |
| `PATCH /api/settings` | changes them and writes the file. **The only route that chooses a folder**: the one whose files are found, and where a capture is written the database does not take. The folder is made, and a file in it is tried, with the user's rights | the capture folder; else names out of fixed lists, hotkeys, ids of sensors and displays | 2, 3, 6, 9 |

## Capture

| Route | What it has the service do | What it can name | Rules |
|---|---|---|---|
| `GET /api/capture/state` | says how it stands | - | 6 |
| `GET /api/capture/status` | the same, by its earlier name | - | 6 |
| `GET /api/capture/processes` | starts PresentMon for half a minute and lists who shows pictures | - | 1, 4, 6 |
| `PUT /api/capture/target` | makes one of the listed processes the target, which is also the one the overlay goes into | the number of a process; one that is not in the list is refused with 404 | 5, 6 |
| `DELETE /api/capture/target` | lets the service choose again | - | 5, 6 |
| `POST /api/capture/ignore` | leaves programs of a name alone. It takes away from what the service touches and adds nothing | a name, compared with those of the list and written into a file of its own | 5, 6, 9 |
| `DELETE /api/capture/ignore/{name}` | takes a name off again. What the anti-cheat rules exclude stays excluded | the same | 5, 6, 9 |
| `POST /api/capture/start` | captures the target and stores it in the database. Only where that does not take it, a file goes into the capture folder, named after the process and the time | - | 2, 5, 6, 9 |
| `POST /api/capture/stop` | ends that | - | 6, 9 |
| `GET /api/capture/history` | says the last runs | - | 6 |
| `DELETE /api/capture/history` | forgets them. Their records stay | - | 6 |
| `GET /api/capture/log` | says the lines of the capture view, not the log file | - | 6 |
| `GET /api/capture/settings` | says them | - | 6 |
| `PATCH /api/capture/settings` | changes them. The sound is one of three names, which stand for files that ship with the service | names out of fixed lists, hotkeys | 1, 6, 9 |

## Records

| Route | What it has the service do | What it can name | Rules |
|---|---|---|---|
| `GET /api/records` | searches the index | search texts, as parameters of the database's query | 6 |
| `GET /api/records/games` | says the names of the games | - | 6 |
| `GET /api/records/{id:guid}` | reads the capture of a record | an id of the index | 2, 6, 9 |
| `GET /api/records/{id:guid}/analysis` | the same, and computes | an id, names of metrics | 2, 6, 9 |
| `GET /api/records/{id:guid}/series` | the same | an id, names of curves | 2, 6, 9 |
| `GET /api/records/{id:guid}/sensors` | the same | an id | 2, 6, 9 |
| `GET /api/records/{id:guid}/power` | the same | an id | 2, 6, 9 |
| `PATCH /api/records/{id:guid}` | writes seven texts into the capture's file. The index says which file that is, and the index is a file the user can change: so it has to lie in the capture folder, and is written with the user's rights. Of a capture that is in the database it writes them there | an id, the texts | 2, 6, 9 |
| `DELETE /api/records/{id:guid}` | moves the capture's file to the recycle bin. The same holds, and the user himself has to be allowed to delete it. A capture that is only in the database is written into the capture folder for that first, under the last part of the name it came with, or the one 1.x would have given it, and over no other file | an id | 2, 6, 9 |
| `GET /api/records/{id:guid}/file` | gives out the capture as a file of 1.x: put together from the database, or the text of the file the index names, read with the user's rights. It writes nothing; the window saves it where the user says | an id | 2, 6, 9 |
| `POST /api/records/export` | the same for several captures or all, as a ZIP archive that is made while it is sent. **No path is asked for**: writing them into a folder would have been a second route that names one. The names in the archive are made by the service and lead nowhere; what could not be read is in a list, without its contents | ids | 2, 6, 9 |
| `GET /api/records/import/sources` | reads where CapFrameX 1.x kept its captures and counts them, and those in the capture folder; says what is free on the drive of the database | - | 2, 6, 9 |
| `GET /api/records/import/run` | says how far the import in the background is, and which files it could not use | - | 6 |
| `POST /api/records/import/run` | starts one: without a path of all that the route above counts, which is how the first start asks; with one like `POST /api/records/import` below. One at a time, and only while the drive has room for it | a path | 2, 6, 9 |
| `POST /api/records/import/run/cancel` | stops it | - | 6 |
| `DELETE /api/records/import/run` | forgets what came of it | - | 6 |
| `POST /api/records/import` | **reads any file or folder the caller names** and copies the captures in it into the database. It may lie anywhere, since that is what an import is for, and is read with the user's rights: what he could not read himself is not read, and no error tells of its contents | a path | 2, 6, 9 |
| `POST /api/aggregation/preview` | reads the captures of up to a hundred records and computes | ids, names of metrics | 2, 6, 9 |
| `POST /api/aggregation` | the same, and stores the result as a new capture in the database, or like a capture as a file. The name of that comes out of the first capture, which anybody may have written: nothing in it can lead out of the folder | ids, names of metrics | 2, 6, 9 |
| `POST /api/report` | reads the captures of up to a thousand records and computes | ids | 2, 6, 9 |
| `GET /api/analysis/metrics` | says which metrics there are | - | 6 |

## Captures for somebody else

A file goes from one user to another by whatever way they have, and no server of ours is between them. The service reads what a stranger has made, as an administrator. So none of these routes names a file: the page hands over the content.

| Route | What it has the service do | What it can name | Rules |
|---|---|---|---|
| `POST /api/share` | gives out captures as `POST /api/records/export` does, with a text about them. It writes nothing; the window saves it where the user says | ids, a title, a note, a comparison as `POST /api/comparisons` has it | 2, 6, 9 |
| `POST /api/share/look` | reads the body of the request, 256 MB at most, and says which captures are in it. It is kept in memory, unpacked into no folder, and counted while it is unpacked. The names in it are shown and lead nowhere | - | 2, 6 |
| `POST /api/share/import` | the same, and stores the captures in the database, and the comparison under a name that is free | places in the file | 2, 6 |

## Comparisons

They are lines of the database and no files.

| Route | What it has the service do | What it can name | Rules |
|---|---|---|---|
| `GET /api/comparisons` | lists them | - | 6 |
| `GET /api/comparisons/{id:guid}` | says one | an id | 6 |
| `POST /api/comparisons` | saves one | a name and texts, ids of records, names of metrics | 6, 9 |
| `PATCH /api/comparisons/{id:guid}` | changes one | the same | 6, 9 |
| `POST /api/comparisons/{id:guid}/duplicate` | copies one | an id, a name | 6, 9 |
| `DELETE /api/comparisons/{id:guid}` | deletes one. The records in it stay | an id | 6, 9 |

## Sensors

| Route | What it has the service do | What it can name | Rules |
|---|---|---|---|
| `GET /api/sensors` | finds the hardware, for which the signed driver that ships with the service may be installed and loaded, and lists its sensors | - | 1, 4, 6 |
| `PATCH /api/sensors` | chooses which are logged, and how often they are read | ids of sensors, kept as names | 4, 6, 9 |
| `POST /api/sensors/refresh` | finds the hardware again | - | 1, 4, 6 |
| `POST /api/sensors/leases` | reads sensors for as long as somebody asks for them. An id that is none reads nothing; there is no way to name a register, a port or an address | ids of sensors | 4, 6 |
| `PUT /api/sensors/leases/{id}` | goes on with that | an id the service gave out | 4, 6 |
| `DELETE /api/sensors/leases/{id}` | ends it | the same | 4, 6 |
| `GET /api/sensors/history` | says what was read in the last ten minutes at most | ids of sensors | 4, 6 |

## Power measurement

Two devices can be asked, by the readers the service has for them. A request names one of the two and, for the one at a serial port, that port. **What is sent to the port is
fixed**: the start command of the device. So a program of the user can have it sent to another device at a serial port of this PC, which it can do itself: such a port is open to every
user of Windows, and on Linux the service is the user. For the other device the service on Linux asks the serial ports with the numbers of a BENCHLAB on USB; other devices have them too, and
get a zero byte before it is clear that they are none. On Windows the service starts BENCHLAB's own program with administrator rights. It lies in the program's folder (rule 1), is started without any argument of the caller,
and its web server, which would answer without a token, is switched off in the settings that ship with it.

| Route | What it has the service do | What it can name | Rules |
|---|---|---|---|
| `GET /api/power` | says whether one measures, which there could be, and lists the serial ports | - | 6 |
| `GET /api/power/readings` | says what was measured in the last ten minutes at most | - | 6 |
| `POST /api/power/start` | begins to measure | one of two names, a serial port | 1, 4, 6 |
| `POST /api/power/stop` | ends it | - | 6 |

## Overlay

A design is a document the caller writes. What becomes of it is under "What stays".

| Route | What it has the service do | What it can name | Rules |
|---|---|---|---|
| `GET /api/overlay/ways` | says how the overlay can be shown, and on which displays | - | 6 |
| `GET /api/overlay/presets` | lists the designs that ship with the service | - | 6 |
| `GET /api/overlay/profiles` | lists the user's | - | 6, 9 |
| `GET /api/overlay/profiles/{id}` | reads one; this is also the export, whose file the window writes | the name of a file in the folder's list, compared with it and never put into a path | 2, 6, 9 |
| `POST /api/overlay/profiles` | writes a new one. Its file's name is made of letters and digits of the design's name | a document of 1 MB at most, a name, the id of one to copy or of a template | 2, 6, 9 |
| `PATCH /api/overlay/profiles/{id}` | writes one anew | the same | 2, 6, 9 |
| `DELETE /api/overlay/profiles/{id}` | deletes one, and its unsaved edits. Not into the recycle bin: it is no capture, and the rule is for those | an id of the list | 2, 6, 9 |
| `POST /api/overlay/import` | says what fitting a design to this PC changes, and writes nothing | a document | 6 |
| `GET /api/overlay/sources` | finds the hardware and says what a tile can show | - | 1, 4, 6 |
| `GET /api/overlay/fonts` | lists the fonts of this PC | - | 6 |
| `GET /api/overlay/state` | says how the overlay stands | - | 6 |
| `POST /api/overlay/active` | shows a design in the target's window, for which **CapFrameX's own hook goes into that process**. The process is the capture's target (rule 5), the hook the one of the installation (rule 1), and the rules against anti-cheat programs hold. Where RTSS is the chosen way, nothing goes into it, and **RTSS is started where it does not run**: the program the registry of the machine names, and only if nobody but an administrator can change its folder (rule 1) | an id of the list | 1, 5, 6, 9 |
| `POST /api/overlay/preview` | draws a design into a picture of limited size | a document or an id, values for its tiles, a colour | 6, 9 |
| `POST /api/overlay/preview/layout` | the same, and says where the tiles are | the same | 6, 9 |
| `GET /api/overlay/editor` | lists what is being edited | - | 6 |
| `GET /api/overlay/editor/templates` | lists what a design can begin with | - | 6 |
| `GET /api/overlay/editor/contents/{overlayId}` | reads the tiles of a design | an id of the lists | 2, 6, 9 |
| `POST /api/overlay/editor` | opens one | an id of the list | 2, 6, 9 |
| `GET /api/overlay/editor/{id}` | says how it stands | an id the service gave out | 6 |
| `POST /api/overlay/editor/{id}/edit` | changes it, and keeps the unsaved edits in a file named after the profile | the same; tiles by their place in the design, texts, a picture as text | 6, 9 |
| `POST /api/overlay/editor/{id}/undo` | takes an edit back | the same | 6, 9 |
| `POST /api/overlay/editor/{id}/redo` | brings it back | the same | 6, 9 |
| `POST /api/overlay/editor/{id}/snap` | computes where a tile lands | the same | 6 |
| `POST /api/overlay/editor/{id}/save` | writes the design to its profile | the same | 2, 6, 9 |
| `DELETE /api/overlay/editor/{id}` | closes it and deletes its unsaved edits | the same | 6, 9 |

## The MCP server

`/mcp` is no route of the API. It stands in front of it with an access of its own (`McpGuard`), because a client is set up once and the token of the session changes with every start. It is
**off until the user switches it on**, and then asks for a token that is made at that moment, lies in the user's settings and opens nothing else; the token of the session does not open it. The
address and the own `Host` are those of rule 6. An `Origin` is refused whatever it says: no client of ours is a web page.

Whoever has that token is a program of the user like the others, and gets less than the API gives: no folder can be chosen, no file named, no capture deleted or shared, nothing installed, the service
not ended, and neither this server's switch nor its token read or changed. What is new is who decides: an assistant acts on texts it reads, and some of those are somebody else's, such as the
comment of a capture from another PC. So a tool does nothing the user could not undo or make again, with two exceptions that say so in their descriptions: deleting a design and replacing one.

`McpToolTests` compares this table with what is offered. The rules are those of the routes the tools stand for.

| Tools | What they have the service do | What they can name | Rules |
|---|---|---|---|
| `cfx_ping`, `cfx_diagnose_general`, `cfx_get_current_system`, `cfx_get_config` | say what works, what the PC is and how CapFrameX is set up. The access token is left out | a section of the settings | 6 |
| `cfx_set_config` | changes settings as `PATCH /api/settings` does. The capture folder and this server are refused | what the route can, without the folder | 3, 6, 9 |
| `cfx_list_records`, `cfx_search_records`, `cfx_get_record`, `cfx_get_metrics`, `cfx_compare_records`, `cfx_find_regressions`, `cfx_find_outliers`, `cfx_detect_system_drift`, `cfx_get_frametimes`, `cfx_find_stutters`, `cfx_find_freezes`, `cfx_get_low_fps_windows`, `cfx_get_metric_over_time`, `cfx_get_runs_consistency`, `cfx_analyze_bottleneck`, `cfx_get_sensor_summary`, `cfx_get_sensor_time_series`, `cfx_correlate_sensors_with_frametime`, `cfx_get_pmd_summary`, `cfx_get_pmd_time_series` | read captures and compute numbers from them | ids of the database; 1.9's ids, which are paths, are none | 2, 6, 9 |
| `cfx_set_record_comment` | writes the comment of a capture | an id of the database, a text | 2, 6, 9 |
| `cfx_list_processes`, `cfx_get_capture_status`, `cfx_get_capture_timeline`, `cfx_wait_for_capture_completion` | say what draws and what the capture does. The last one waits, 30 minutes at most | - | 6 |
| `cfx_start_capture` | captures a program, for a time and with a comment of its own; the settings stay | the name of a process, looked up in the list | 5, 6 |
| `cfx_stop_capture` | ends the capture, which is stored | - | 6, 9 |
| `cfx_list_sensor_sources`, `cfx_get_live_sensor_snapshot`, `cfx_get_logged_sensors` | read the sensors once | a text to look for | 4, 6 |
| `cfx_set_logged_sensors` | chooses what captures log | ids of sensors, compared with what the hardware has | 4, 6, 9 |
| `cfx_get_pmd_status`, `cfx_start_pmd`, `cfx_stop_pmd` | as the routes under "Power measurement" | one of two names, a serial port | 1, 4, 6 |
| `cfx_get_tile_design_guide`, `cfx_list_tile_profiles`, `cfx_list_tile_templates`, `cfx_list_tile_sources`, `cfx_get_tile_profile`, `cfx_render_tile_profile` | say and draw what designs there are, and what a tile can show | the id or name of a design, looked up in the list; a document | 2, 6 |
| `cfx_create_tile_profile`, `cfx_update_tile_profile`, `cfx_edit_tile_profile`, `cfx_import_tile_profile`, `cfx_rename_tile_profile`, `cfx_delete_tile_profile` | keep, change and delete designs as the routes do. One the user edits and has not saved is left alone | the same; a name | 2, 6, 9 |
| `cfx_activate_tile_profile`, `cfx_deactivate_tile_profile` | show a design, or end the overlay | the same | 6, 9 |

## What a client can put in

Three of them are paths, one is the number of a process, and none is the name of a file.

| Input | What it is | What becomes of it |
|---|---|---|
| `UpdateRequest.Version` | a version of CapFrameX | compared with the list; its file is named by the parsed number |
| `PathSettingsPatch.CaptureDirectory` | **a path**, of a folder | rules 2 and 3. Refused: relative ones, devices (`\\.\`, `\\?\`, `nul`, `com1`, with any extension), pipes, a second content of a file (`a:b`), names that end with a dot or a space, folders of Windows, programs and other users, also behind a link. `..` is resolved first. A share of another PC is taken |
| `ImportRequest.Path`, `ImportRunRequest.Path` | **a path**, of a file or folder | rule 2, the same forms. It may lie anywhere the user can read |
| `CaptureTargetRequest.ProcessId` | **the number of a process** | rule 5: only one of the list |
| `Records.id`, `RecordSensors.id`, `RecordPower.id`, `Comparisons.id`, `AggregationRequest.RecordIds`, `ReportRequest.Ids`, `RecordExportRequest.Ids`, `ShareRequest.Ids`, `ComparisonSetItemRequest.RecordId`, `ComparisonOptionsDto.Baseline`, `ComparisonSettingsPatch.LastSetId` | an id of the database, a GUID | looked up. The path of the capture behind it comes out of the database and is held for the user's word, not for ours |
| `Overlay.id`, `OverlayEditor.overlayId`, `OpenOverlayEditorRequest.ProfileId`, `OverlayActiveRequest.ProfileId`, `OverlayPreviewRequest.ProfileId`, `CreateOverlayProfileRequest.CopyOf` | the id of a design, which is the name of its file without `.json` | looked up in the list of the folder, letter by letter. Only a name that came out of the list is put into a path |
| `CreateOverlayProfileRequest.Template`, `OverlayPreviewRequest.TemplateId` | the id of a template | looked up in a list of the program |
| `OverlayEditor.id`, `OverlayPreviewRequest.EditorId`, `Sensors.id` | an id the service gave out | looked up in memory |
| `UpdateOverlayProfileRequest.ExpectedRevision` | the state of a design the caller knows | compared |
| `CreateOverlayProfileRequest.Design`, `UpdateOverlayProfileRequest.Design`, `OverlayImportRequest.Design`, `OverlayPreviewRequest.Design` | a document | 1 MB at most where it is kept; parsed here and by the overlay's renderer ("What stays") |
| `OverlayNewTileDto.DataUri` | a picture as text | decoded here and by the renderer, with a limit for its size ("What stays"). No address and no path: nothing is fetched |
| `OverlayPreviewRequest.Values`, `OverlayPreviewRequest.Background`, `OverlayEditOperation.Values` | values for tiles, a colour | checked against what a tile has |
| `OverlayEditOperation.Op`, `OverlayNewTileDto.Kind`, `OverlaySnapRequest.Gesture` | a name out of a fixed list | refused if it is not in it |
| `OverlayEditOperation.Path`, `OverlayEditOperation.Paths`, `OverlayEditOperation.Parent`, `OverlaySnapRequest.Path`, `OverlaySnapRequest.Paths`, `OverlaySnapRequest.Parent` | the place of a tile in the design, such as `3.1`. Not a path of a file | looked up in the design |
| `OverlayEditOperation.Profile` | the id of a design to add | looked up like the others |
| `OverlayNewTileDto.Key` | what a tile shows | kept; what is no reading of this PC stays empty |
| `CreateOverlayProfileRequest.Name`, `UpdateOverlayProfileRequest.Name` | the name of a design | 100 characters, no slash; a new file is named after its letters and digits, never after a device |
| `Capture.name`, `CaptureIgnoreRequest.Name` | the name of a program | compared, and kept in a list. Sent to `updates.capframex.com` where the user has switched that on (`CaptureSettingsPatch.SuggestIgnored`), where a program of the user could send it itself |
| `CrashReport.id` | the id of the report that waits | compared with its own; no name of a file |
| `SendCrashReportRequest.Comment` | a text | 4,000 characters, without control characters; goes into the report and nowhere else |
| `CaptureSettingsPatch.HotkeySound` | one of three names | the file that ships with the service for it |
| `CaptureSettingsPatch.Hotkey`, `CaptureSettingsPatch.ResetHistoryHotkey` | a combination of keys | parsed; it starts and stops captures and does nothing else |
| `AggregationRequest.SecondMetric`, `AggregationRequest.ThirdMetric`, `AggregationRequest.RelatedMetric`, `AggregationSettingsPatch.SecondMetric`, `AggregationSettingsPatch.ThirdMetric`, `AggregationSettingsPatch.RelatedMetric`, `CaptureSettingsPatch.SecondMetric`, `CaptureSettingsPatch.ThirdMetric`, `CaptureSettingsPatch.RelatedMetric`, `CaptureSettingsPatch.OutlierHandling`, `AnalysisSettingsPatch.LShapeMetric`, `AnalysisSettingsPatch.Metrics`, `AnalysisSettingsPatch.OutlierMethod`, `Records.kinds`, `Records.lshape`, `Records.metrics`, `Records.outliers`, `Records.samples`, `Records.sort`, `ReportSettingsPatch.Columns`, `ComparisonOptionsDto.Metrics` | names out of fixed lists | refused if they are not in them |
| `ComparisonOptionsDto.Curve`, `ComparisonOptionsDto.Samples`, `ComparisonOptionsDto.Sort`, `ComparisonOptionsDto.Tab`, `ComparisonOptionsDto.LabelFirst`, `ComparisonOptionsDto.LabelSecond` | words of the comparison view | kept for it, with a limit for their length; the service does nothing by them |
| `AppearanceSettingsPatch.Theme`, `WindowSettingsPatch.Mode`, `OverlaySettingsPatch.Anchor`, `OverlaySettingsPatch.Delivery` | names out of fixed lists | the same |
| `OverlaySettingsPatch.Display` | the id of a display | kept; one that is not there means the game's |
| `StartPowerRequest.Meter`, `PowerSettingsPatch.Meter` | one of two names | looked up in a list of the program |
| `StartPowerRequest.Port`, `PowerSettingsPatch.Port` | the name of a serial port | has to be one of those the system lists at that moment (on Linux those on USB); only then it is opened, by the name out of that list |
| `SensorLeaseRequest.SensorIds`, `Sensors.ids`, `SensorSettingsPatch.Logged` | ids of sensors | compared with what the hardware has |
| `Records.search`, `Records.game` | texts to look for | parameters of a query, never part of its text |
| `RecordEdit.GameName`, `RecordEdit.Comment`, `RecordEdit.Processor`, `RecordEdit.Gpu`, `RecordEdit.SystemRam`, `RecordEdit.Motherboard`, `RecordEdit.ResolutionInfo` | texts | written into the capture as JSON. The name of the process, which gives an aggregate its file name, cannot be changed here; a file from elsewhere can have any |
| `CreateComparisonSetRequest.Name`, `CreateComparisonSetRequest.Description`, `UpdateComparisonSetRequest.Name`, `UpdateComparisonSetRequest.Description`, `DuplicateComparisonSetRequest.Name`, `ComparisonSetItemRequest.Label`, `ComparisonSetItemRequest.Caption`, `OverlayGroupMemberChangeDto.Label` | texts | kept |
| `ShareRequest.Title`, `ShareRequest.Note` | texts | written into the file that is given out, as JSON, with a limit for their length. The answer suggests a name for it out of the title, without anything a name must not have |

## What stays

What the review found and does not close. None of it is new with W4.

- **RTSS shows the texts of anybody.** Its memory is open to every program of the user, so another one can change ours there, or read it: readings and names of hardware. The service writes nothing else into it and believes nothing it reads there (Windows plan, W9.7).

- **A program of the user can answer in place of BENCHLAB's**, on the pipe that one is asked by. It hears our questions for readings and can give wrong ones, which are taken for numbers and nothing else. Our rights it does not get: the pipe is opened for identification only.

- **Documents and pictures are parsed by an administrator.** A design goes through the renderer's own code (C++) and its pictures through Windows' decoders, a capture through a JSON
  parser, and the database, which the user can change, through SQLite and what is packed in it through .NET's Zstandard. An error in one of these that lets a document run code would run it as an administrator. Sizes are limited; that is
  not the same. A renderer in a process without these rights would close it, and is a change of its own (Windows plan, section 4, "To evaluate").
- **A program of the user can use up the service**: import a file of gigabytes, start and stop, end it. It could do the same to the PC.
- **An assistant reads texts of others.** A comment in a capture from another PC can tell it to do something. What the tools let it do is in the table of the MCP server; what it does with its own other tools, such as a shell, is
  not in our hands.
- **What the hook does in the target** is 1.9's: the review ends where the process is chosen and the DLL is the one of the installation.
