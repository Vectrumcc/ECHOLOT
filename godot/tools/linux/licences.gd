# Writes the licences of the engine and its parts:  godot --headless --script licences.gd -- <file>
extends SceneTree

func _init() -> void:
	var out := FileAccess.open(OS.get_cmdline_user_args()[0], FileAccess.WRITE)
	out.store_string("Godot Engine\n\n" + Engine.get_license_text() + "\n\nParts of the engine\n")
	for part in Engine.get_copyright_info():
		out.store_string("\n" + part.name + "\n")
		for piece in part.parts:
			for who in piece.copyright:
				out.store_string("  (c) " + who + "\n")
			out.store_string("  Licence: " + piece.license + "\n")
	var texts := Engine.get_license_info()
	for name in texts:
		out.store_string("\n\n==== " + name + " ====\n\n" + texts[name] + "\n")
	quit()
