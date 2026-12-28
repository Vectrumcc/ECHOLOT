@tool
## Pictures of the models as phones need them.

## Longest side in px. The screen of a phone has about 1080 lines: more would only cost memory.
const LONGEST := 2048

## Every picture that a model carries, each once.
static func of(node: Node, found: Array[ImageTexture] = []) -> Array[ImageTexture]:
	if node is MeshInstance3D and node.mesh:
		for s: int in node.mesh.get_surface_count():
			var m := node.mesh.surface_get_material(s) as BaseMaterial3D
			if m:
				for p in BaseMaterial3D.TEXTURE_MAX:
					var t := m.get_texture(p) as ImageTexture
					if t and not found.has(t):
						found.append(t)
	for c in node.get_children():
		of(c, found)
	return found

## From BC1, BC3 and BC5 to ETC2 of the same kind, as large as before or smaller. False = left as it is.
static func pack(image: Image) -> bool:
	var channels: Image.UsedChannels
	match image.get_format():
		Image.FORMAT_DXT1: channels = Image.USED_CHANNELS_RGB
		Image.FORMAT_DXT5: channels = Image.USED_CHANNELS_RGBA
		Image.FORMAT_RGTC_RG: channels = Image.USED_CHANNELS_RG
		_: return false
	if image.decompress() != OK:
		push_error("a picture could not be unpacked")
		return false
	smaller(image)
	if image.compress_from_channels(Image.COMPRESS_ETC2, channels) != OK:
		push_error("a picture could not be packed")
		return false
	return true

## Leaves out the largest mip levels. The others stay as they are: those of colours are averaged as light.
static func smaller(image: Image) -> void:
	var w := image.get_width()
	var h := image.get_height()
	var level := 0
	while maxi(w, h) > LONGEST and image.has_mipmaps():
		level += 1
		w /= 2
		h /= 2
	if level > 0:
		image.set_data(w, h, true, image.get_format(), image.get_data().slice(image.get_mipmap_offset(level)))
