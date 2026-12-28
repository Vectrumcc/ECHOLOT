@tool
extends EditorPlugin
## Android only: the graphics chips of phones cannot read the block formats of computers (BC1, BC3, BC5) that ../pack_pictures.gd uses. The engine would
## unpack every picture while loading, eight times as large, and Android ends the game for want of memory.

const Export := preload("export.gd")

var export := Export.new()

func _enter_tree() -> void:
	add_export_plugin(export)

func _exit_tree() -> void:
	remove_export_plugin(export)
