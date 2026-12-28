extends SceneTree
## Whether the last export for Android has packed all pictures for phones. scripts/android.sh runs it: godot --headless --path game --script res://import/phone/check.gd
## Ends with 1 if one is missing.

const Pictures := preload("pictures.gd")
const GOOD := [Image.FORMAT_ETC2_RGB8, Image.FORMAT_ETC2_RGBA8, Image.FORMAT_ETC2_RG11]
const FOLDER := "res://.godot/exported"

var bad := 0
var pictures := 0
var bytes := 0
var files := {}

func _init() -> void:
	# The newest list of what was changed: source::md5::time::copy
	var newest := ""
	for folder in DirAccess.get_directories_at(FOLDER):
		var list := "%s/%s/file_cache" % [FOLDER, folder]
		if FileAccess.file_exists(list) and (newest == "" or FileAccess.get_modified_time(list) > FileAccess.get_modified_time(newest)):
			newest = list
	for line in FileAccess.get_file_as_string(newest).split("\n") if newest != "" else PackedStringArray():
		var fields := line.split("::")
		if fields.size() == 4:
			files[fields[0]] = fields[3] if fields[3] != "" else fields[0]
	look("res://assets")
	if pictures < 100:
		fail("only %d pictures found" % pictures)
	print("%d pictures, %.0f MB in the memory of the graphics chip" % [pictures, bytes / 1e6])
	quit(1 if bad else 0)

func look(folder: String) -> void:
	for sub in DirAccess.get_directories_at(folder):
		look(folder + "/" + sub)
	for file in DirAccess.get_files_at(folder):
		var path := folder + "/" + file
		if file.ends_with(".glb"):
			if not files.has(path):
				fail(path + " was not exported")
				continue
			var scene := (load(files[path]) as PackedScene).instantiate()
			for texture in Pictures.of(scene):
				picture(path, texture.get_image())
			scene.free()
		elif file.ends_with(".res"):
			picture(path, load(files.get(path, path)) as Image)

func picture(path: String, image: Image) -> void:
	pictures += 1
	bytes += image.get_data_size()
	# A few tiny ones are not packed at all, on computers neither.
	if image.is_compressed() and not GOOD.has(image.get_format()):
		fail("%s: a picture in format %d" % [path, image.get_format()])
	if maxi(image.get_width(), image.get_height()) > Pictures.LONGEST:
		fail("%s: a picture of %d px" % [path, image.get_width()])
	if not image.has_mipmaps() and image.is_compressed():
		fail(path + ": a picture without mip levels")

func fail(text: String) -> void:
	bad += 1
	print("BAD   " + text)
