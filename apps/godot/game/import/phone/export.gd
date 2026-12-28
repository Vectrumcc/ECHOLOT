@tool
extends EditorExportPlugin
## The exported files are copies in .godot/exported, which Godot keeps until a model or the number in _get_customization_configuration_hash changes.

const Pictures := preload("pictures.gd")
const LABELS := "res://assets/labels_en/"

func _get_name() -> String:
	return "echolot_phone_pictures"

## Raise it when pictures.gd does something else.
func _get_customization_configuration_hash() -> int:
	return 1

func _begin_customize_scenes(_platform: EditorExportPlatform, features: PackedStringArray) -> bool:
	return features.has("android")

func _begin_customize_resources(_platform: EditorExportPlatform, features: PackedStringArray) -> bool:
	return features.has("android")

func _customize_scene(scene: Node, path: String) -> Node:
	if not path.ends_with(".glb"):
		return null
	var changed := false
	for texture in Pictures.of(scene):
		var image := texture.get_image()
		if Pictures.pack(image):
			texture.set_image(image)
			changed = true
	return scene if changed else null

## The pictures with labels, which Render/Labels.cs loads by themselves.
func _customize_resource(resource: Resource, path: String) -> Resource:
	if path.begins_with(LABELS) and resource is Image and Pictures.pack(resource):
		return resource
	return null
