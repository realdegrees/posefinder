"""Runs inside Unreal, started from Unity by Tools > Posefinder > Import Game Animation Sample Clips. For every clip it writes
  <clip>.fbx          the bones, as Unreal exports them
  <clip>.motion.json  when each foot stands, the events, and where a search never lands: the notes this package reads
"""
import json
import os
import traceback

import unreal

OUT = os.environ["POSEFINDER_OUT"].replace("\\", "/")
HAVE = os.environ.get("POSEFINDER_HAVE", "").replace("\\", "/")  # where clips from earlier runs are. They are not written again
GROUPS = [each.lower() for each in os.environ.get("POSEFINDER_GROUPS", "").split(",") if each]
STYLES = [each.lower() for each in os.environ.get("POSEFINDER_STYLES", "").split(",") if each and each.lower() != "all"]
LIMIT = int(os.environ.get("POSEFINDER_LIMIT", "0"))  # a few clips from everywhere, to try it out
CLIPS = "/Game/Characters/UEFN_Mannequin/Animations"
NO_ENTRY = {"AnimNotifyState_PoseSearchExcludeFromDatabase", "AnimNotifyState_PoseSearchBlockTransition"}

library = unreal.AnimationLibrary


def spans(clip, curve, length):
    """Where a curve is up. The contact curves are steps: a value holds until the next key."""
    times, values = library.get_float_keys(clip, curve)
    found, start = [], None
    for time, value in zip(times, values):
        if value > 0.5 and start is None:
            start = time
        elif value <= 0.5 and start is not None:
            found.append((start, time))
            start = None
    if start is not None:
        found.append((start, length))
    return [{"start": round(a, 4), "end": round(b, 4)} for a, b in found if b > a]


def notes(clip):
    length = library.get_sequence_length(clip)
    curves = {str(name) for name in library.get_animation_curve_names(clip, unreal.RawCurveTrackTypes.RCT_FLOAT)}
    left = spans(clip, "contact_l", length) if "contact_l" in curves else []
    right = spans(clip, "contact_r", length) if "contact_r" in curves else []
    events, no_entry = [], []
    for event in library.get_animation_notify_events(clip):
        state = event.get_editor_property("notify_state_class")
        notify = state or event.get_editor_property("notify")
        kind = notify.get_class().get_name() if notify else ""
        time = library.get_anim_notify_event_trigger_time(event)
        if kind in NO_ENTRY:
            end = min(length, time + library.get_anim_notify_event_duration(event))
            no_entry.append({"start": round(time, 4), "end": round(end, 4)})
        elif not state:
            name = str(event.get_editor_property("notify_name")).split(": ")[-1]
            events.append({"name": name, "time": round(time, 4)})
    return {"hasContacts": bool(left or right), "left": left, "right": right, "tags": [], "events": events, "noEntry": no_entry}


def write_fbx(clip, path):
    options = unreal.FbxExportOption()
    for name in ("export_preview_mesh", "export_morph_targets", "level_of_detail", "collision"):
        options.set_editor_property(name, False)
    options.set_editor_property("bake_material_inputs", unreal.FbxMaterialBakeMode.DISABLED)
    task = unreal.AssetExportTask()
    for name, value in (("object", clip), ("filename", path), ("exporter", unreal.AnimSequenceExporterFBX()), ("automated", True),
                        ("prompt", False), ("replace_identical", True), ("options", options)):
        task.set_editor_property(name, value)
    if not unreal.Exporter.run_asset_export_task(task) or not os.path.exists(path):
        raise RuntimeError("Unreal wrote no file")


def extract(data, base):
    os.makedirs(os.path.dirname(base), exist_ok=True)
    clip = data.get_asset()
    # Written beside the target under another name first, so that a stopped run leaves no half file.
    part = os.path.join(os.path.dirname(base), "~part.fbx")
    write_fbx(clip, part)
    with open(base + ".motion.json", "w", encoding="utf-8") as file:
        json.dump(notes(clip), file)
    os.replace(part, base + ".fbx")


registry = unreal.AssetRegistryHelpers.get_asset_registry()
registry.search_all_assets(True)
wanted = []
for data in registry.get_assets_by_path(CLIPS, recursive=True):
    name, below = str(data.asset_name), str(data.package_path)[len(CLIPS):]
    if str(data.asset_class_path.asset_name) != "AnimSequence" or not name.startswith("M_") or "Additive" in name:
        continue
    if STYLES and name.split("_")[1].lower() not in STYLES:
        continue
    if GROUPS and not any((below + "/").lower().startswith("/" + group + "/") for group in GROUPS):
        continue
    wanted.append((data, below + "/" + name))
wanted.sort(key=lambda each: each[1])
if LIMIT:
    wanted = wanted[::max(1, len(wanted) // LIMIT)][:LIMIT]


def there(name):
    return os.path.exists(OUT + name + ".fbx") or (HAVE and os.path.exists(HAVE + name + ".fbx"))


def report(state):
    """Unity reads this to show how far it is."""
    with open(OUT + "/progress.part", "w", encoding="utf-8") as file:
        json.dump({"state": state, "wanted": len(wanted), "done": len(wanted) - len(todo) + tried, "failed": failed}, file)
    os.replace(OUT + "/progress.part", OUT + "/progress.json")


os.makedirs(OUT, exist_ok=True)
todo = [each for each in wanted if not there(each[1])]
failed, tried = [], 0
report("running")
for data, name in todo:
    try:
        extract(data, OUT + name)
    except Exception:
        failed.append(str(data.asset_name))
        unreal.log_warning("Extract: {} failed\n{}".format(data.asset_name, traceback.format_exc()))
    tried += 1
    if tried % 5 == 0:
        report("running")
    if tried % 25 == 0:
        unreal.SystemLibrary.collect_garbage()
report("finished")
