#!/usr/bin/env python3
"""Validate native narrative structure, shared identity names and PO references without rewriting sources."""
import hashlib
import json
from pathlib import Path
import re
import sys
from validate_catalog import CatalogError, read_catalog


def unique_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise CatalogError(f"Duplicate JSON field: {key}")
        result[key] = value
    return result


def validate(root):
    data = root / "godot/data"
    messages = read_catalog((root / "godot/Localization/zh_CN.po").read_text(encoding="utf-8"))
    story = json.loads((data / "grayflag-story.json").read_text(encoding="utf-8"), object_pairs_hook=unique_object)
    staging = json.loads((data / "grayflag-staging.json").read_text(encoding="utf-8"), object_pairs_hook=unique_object)
    portraits = json.loads((data / "portrait-catalog.json").read_text(encoding="utf-8"), object_pairs_hook=unique_object)
    hud = json.loads((data / "tactical-hud-art.json").read_text(encoding="utf-8"), object_pairs_hook=unique_object)
    used = set()

    def shape(value, required, optional=()):
        if not isinstance(value, dict) or not set(required) <= value.keys() or value.keys() - set(required) - set(optional):
            raise CatalogError(f"Invalid native narrative fields: {value}")

    def message(key):
        if not isinstance(key, str) or key not in messages:
            raise CatalogError(f"Missing narrative localization key: {key}")
        used.add(key)

    def identities(rows, name):
        ids = [row["id"] for row in rows]
        if any(not isinstance(key, str) or not key.strip() for key in ids) or len(set(ids)) != len(ids):
            raise CatalogError(f"Missing or duplicate {name} ID")

    shape(story, ["schema", "identityNameKeys", "stories", "choices"])
    shape(staging, ["schema", "titleKey", "completionLabelKey", "menu", "menuArt", "chapters", "storyScenes",
                    "battleTotal", "joinAfter", "relationLabelKeys", "resourceLabelKeys", "portraits", "levels", "casts"])
    if story["schema"] != 3 or staging["schema"] != 3:
        raise CatalogError("Native story and staging require schema 3")
    shape(portraits, ["schema", "portraits"])
    if type(portraits["schema"]) is not int or portraits["schema"] != 1 or not isinstance(portraits["portraits"], dict) or not portraits["portraits"]:
        raise CatalogError("Native portraits require a nonempty schema 1 catalog")
    resources = set()
    portrait_sizes = {}
    for identity, asset in portraits["portraits"].items():
        shape(asset, ["resourcePath", "sha256"])
        resource, digest = asset["resourcePath"], asset["sha256"]
        if not re.fullmatch(r"[a-z][a-z0-9-]*", identity) or not isinstance(resource, str) or not re.fullmatch(
                r"res://assets/runtime/narrative-static/char-[a-z0-9-]+\.png", resource):
            raise CatalogError(f"Invalid native portrait resource: {identity}")
        if resource in resources or not isinstance(digest, str) or not re.fullmatch(r"[a-f0-9]{64}", digest):
            raise CatalogError(f"Invalid or duplicate native portrait declaration: {identity}")
        resources.add(resource)
        source = root / "godot" / resource.removeprefix("res://")
        if not source.is_file():
            raise CatalogError(f"Native portrait hash mismatch: {identity}")
        png = source.read_bytes()
        if hashlib.sha256(png).hexdigest() != digest:
            raise CatalogError(f"Native portrait hash mismatch: {identity}")
        if len(png) < 24 or png[:8] != b"\x89PNG\r\n\x1a\n" or png[12:16] != b"IHDR":
            raise CatalogError(f"Native portrait is not a PNG: {identity}")
        portrait_sizes[identity] = (int.from_bytes(png[16:20], "big"), int.from_bytes(png[20:24], "big"))

    def portrait_id(value, context):
        if not isinstance(value, str) or value not in portraits["portraits"]:
            raise CatalogError(f"Unknown native portrait ID in {context}: {value}")

    if not isinstance(staging["portraits"], dict):
        raise CatalogError("Staging portraits must map identities to portrait IDs")
    for identity, value in staging["portraits"].items():
        if identity not in story["identityNameKeys"]:
            raise CatalogError(f"Unknown staging portrait identity: {identity}")
        portrait_id(value, f"staging identity {identity}")
    shape(hud, ["schema", "portraits", "icons", "sourceIconKeys"])
    if hud["schema"] != 2 or not isinstance(hud["portraits"], dict):
        raise CatalogError("Native tactical HUD requires schema 2 portrait bindings")
    for key, binding in hud["portraits"].items():
        shape(binding, ["unitType", "actorKey", "portraitId", "portraitRegion"])
        if not isinstance(binding["unitType"], str) or not binding["unitType"] or not (
                binding["actorKey"] is None or isinstance(binding["actorKey"], str) and binding["actorKey"]):
            raise CatalogError(f"Invalid native HUD portrait binding: {key}")
        if key != (binding["actorKey"] or binding["unitType"]):
            raise CatalogError(f"Native HUD portrait binding key mismatch: {key}")
        if binding["portraitId"] is not None:
            portrait_id(binding["portraitId"], f"HUD binding {key}")
        crop = binding["portraitRegion"]
        if binding["portraitId"] is not None or crop is not None:
            if not isinstance(crop, list) or len(crop) != 4 or any(
                    type(value) is not int or abs(value) > 2**53 - 1 for value in crop
            ) or crop[0] < 0 or crop[1] < 0 or crop[2] <= 0 or crop[2] != crop[3]:
                raise CatalogError(f"HUD portrait requires a square physical-pixel crop: {key}")
            if binding["portraitId"] is not None:
                width, height = portrait_sizes[binding["portraitId"]]
                if crop[0] + crop[2] > width or crop[1] + crop[3] > height:
                    raise CatalogError(f"HUD portrait crop is out of PNG bounds: {key}")
            # Generic regions are idle-frame-local; exporter/runtime own resolved actor-frame bounds.
    identities(story["stories"] + story["choices"], "narrative")
    campaign = json.loads((data / "grayflag-campaign.json").read_text(encoding="utf-8"), object_pairs_hook=unique_object)
    levels = json.loads((data / "grayflag-campaign-levels.json").read_text(encoding="utf-8"), object_pairs_hook=unique_object)
    emitted = {level["id"]: {effect["signal"] for trigger in level.get("scenario", {}).get("triggers", [])
                              for effect in trigger["effects"] if effect["type"] == "emitSignal"}
               for level in levels}
    nodes = {node["id"]: node for node in campaign["nodes"]}
    answers = {}
    for node in nodes.values():
        if node["type"] == "battle" and isinstance(node.get("next"), dict):
            for destination in node["next"].values():
                follow = nodes.get(destination, {})
                if follow.get("type") == "story":
                    answers.setdefault(follow["presentation"], set()).update(emitted.get(node["level"], set()))

    def resource(path, folder, suffix):
        if not isinstance(path, str) or not re.fullmatch(r"res://" + folder + r"/[A-Za-z0-9_/-]+\." + suffix, path):
            raise CatalogError(f"Invalid story asset path: {path}")
        asset = root / "godot" / path.removeprefix("res://")
        if not asset.is_file():
            raise CatalogError(f"Missing story asset: {path}")
        return asset

    for unit in campaign["initial"]["roster"]:
        if unit["id"] not in story["identityNameKeys"]:
            raise CatalogError(f"Missing campaign identity name: {unit['id']}")
    for key in story["identityNameKeys"].values():
        message(key)
    content_text = json.loads((data / "grayflag-content-text.json").read_text(encoding="utf-8"), object_pairs_hook=unique_object)
    for identity in ["laiya", "roderick", "cain", "bran", "mirelle", "tasha", "ivra"]:
        unit_id = f"c01.{identity}"
        name_key = story["identityNameKeys"].get(identity)
        if not name_key or content_text["content"]["units"][unit_id]["name"] != name_key:
            raise CatalogError(f"Named unit must reference shared identity name: {unit_id}")
        obsolete_key = f"content.units.{unit_id}.name"
        if obsolete_key in messages:
            raise CatalogError(f"Duplicate named unit wording: {obsolete_key}")
    for name, cast in staging["casts"].items():
        shape(cast, ["scenePath", "actors"])
        scene = json.loads(resource(cast["scenePath"], "data/scenes", "json").read_text(), object_pairs_hook=unique_object)
        actors = json.loads(resource(scene["actorArtPath"], "data", "json").read_text(), object_pairs_hook=unique_object)
        for identity, actor in cast["actors"].items():
            if identity not in story["identityNameKeys"] or actor not in actors["actors"] or actor not in actors["portraits"]:
                raise CatalogError(f"Unbound cast member: {name}/{identity} -> {actor}")
            resource(actors["portraits"][actor], "assets", "png")
    for name, art in staging["storyScenes"].items():
        shape(art, ["source", "resourcePath", "sha256"], ["cast", "lantern"])
        if "lantern" in art:
            lantern = art["lantern"]
            shape(lantern, ["aftermath", "signal", "shaderPath", "x", "y", "halfWidth", "halfHeight"])
            if lantern["signal"] not in answers.get(lantern["aftermath"], set()):
                raise CatalogError(f"No preceding battle lights this scene: {name}")
            resource(lantern["shaderPath"], "assets", "gdshader")
            for axis, extent in (("x", "halfWidth"), ("y", "halfHeight")):
                if not 0 < lantern[extent] <= min(lantern[axis], 1 - lantern[axis]):
                    raise CatalogError(f"Lantern bounds outside the painting: {name}")
        if "cast" in art:
            if art["cast"] not in staging["casts"]:
                raise CatalogError(f"Unknown scene cast: {name}")
            if hashlib.sha256(resource(art["resourcePath"], "assets", "png").read_bytes()).hexdigest() != art["sha256"]:
                raise CatalogError(f"Backdrop hash mismatch: {name}")
    for row in story["stories"] + story["choices"]:
        if row.get("scene") is not None and row["scene"] not in staging["storyScenes"]:
            raise CatalogError(f"Missing story stage: {row['id']}")
    for row in story["stories"]:
        shape(row, ["id", "chapter", "kickerKey", "titleKey", "dateKey", "locationKey", "summaryKey", "beats"], ["scene", "mission"])
        if not row["beats"]:
            raise CatalogError(f"Story without beats: {row['id']}")
        identities(row["beats"], "beat")
        for beat in row["beats"]:
            shape(beat, ["id", "speaker", "textKey"], ["reply"])
            if "reply" in beat:
                shape(beat["reply"], ["signal", "textKey"])
                if beat["reply"]["signal"] not in answers.get(row["id"], set()):
                    raise CatalogError(f"No preceding battle emits this reply: {row['id']}/{beat['id']}")
            if not re.fullmatch(r"[a-z][a-z-]+", beat["id"]):
                raise CatalogError(f"Beat needs an authored word-based ID, not a numeric position: {beat['id']}")
            if beat["speaker"] not in story["identityNameKeys"]:
                raise CatalogError(f"Unknown narrative speaker: {beat['speaker']}")
        if row.get("mission") is not None:
            shape(row["mission"], ["objectiveKey", "dangerKey", "lessonKey"], ["lessonLabelKey"])
    for row in story["choices"]:
        shape(row, ["id", "chapter", "promptKey", "contextKey", "options"], ["scene", "noteKey"])
        identities(row["options"], "choice option")
        for option in row["options"]:
            shape(option, ["id", "labelKey", "detailKey", "consequenceKey"])

    def references(value):
        if isinstance(value, dict):
            for key, child in value.items():
                if key.endswith("Key"):
                    message(child)
                else:
                    references(child)
        elif isinstance(value, list):
            for child in value:
                references(child)
    references(story)
    message(staging["titleKey"])
    message(staging["completionLabelKey"])
    shape(staging["menu"], ["titleKey", "kickerKey", "descriptionKey", "artAltKey", "continueLabelKey", "restartLabelKey", "newLabelKey", "replacePromptKey"])
    references(staging["menu"])
    for field in ["resourceLabelKeys", "relationLabelKeys"]:
        for key in staging[field].values():
            message(key)
    for chapter in staging["chapters"].values():
        shape(chapter, ["titleKey", "art"])
        message(chapter["titleKey"])
    for level in staging["levels"].values():
        if "scene" in level:
            shape(level, ["chapter", "order", "briefingId", "scene"])
            brief = next((row for row in story["stories"] if row["id"] == level["briefingId"]), {})
            if level["scene"] != brief.get("scene") or level["scene"] not in staging["storyScenes"]:
                raise CatalogError("Staging and briefing disagree on the illustrated scene")
        else:
            shape(level, ["chapter", "order", "briefingId", "chapterArt", "briefingArt"])
        if str(level["chapter"]) not in staging["chapters"]:
            raise CatalogError("Level chapter labels must reference the single chapter owner")
    obsolete = {"title", "completionLabel"} & staging.keys()
    if obsolete:
        raise CatalogError(f"Obsolete literal campaign labels: {obsolete}")
    unused = {key for key in messages if key.startswith(("story.", "choice.", "speaker.", "campaign.grayflag."))} - used
    if unused:
        raise CatalogError(f"Orphaned narrative messages: {sorted(unused)}")
    print(f"PASS native narrative references: {len(used)} content keys, {len(story['stories'])} stories, {sum(len(row['beats']) for row in story['stories'])} semantic beats, {len(story['choices'])} choices.")


if __name__ == "__main__":
    validate(Path(sys.argv[1]).resolve())
