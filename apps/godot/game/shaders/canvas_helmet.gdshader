shader_type canvas_item;
render_mode unshaded;
// An instrument on the inside of the helmet (game/Ui/HelmetPart.cs): a small picture of letters on a bent grid. Mist from the breath makes
// it softer, the golden visor tints it; both from top to bottom, because they come from below and from above (core/Ui/HelmetLook.cs).
uniform sampler2D uPage : filter_linear, repeat_disable;
uniform sampler2D uShade : filter_linear, repeat_disable; // the dark ground, see canvas_helmet_shade
uniform vec4 uLook = vec4(0.);      // mist above, mist below, golden visor above, below
uniform vec2 uStrength = vec2(1.);  // of the letters, above and below
uniform vec2 uSoft = vec2(0.);      // how far the thickest mist spreads the letters, in parts of the picture
uniform vec3 uTint = vec3(1.);

void fragment() {
	float mist = mix(uLook.x, uLook.y, UV.y), dark = texture(uShade, UV).a;
	vec4 c = texture(uPage, UV);
	if (mist > .02) {
		vec2 s = uSoft * mist, t = vec2(-s.x, s.y);
		c = c * .36 + (texture(uPage, UV + s) + texture(uPage, UV - s) + texture(uPage, UV + t) + texture(uPage, UV - t)) * .16;
	}
	// Drawing on a transparent picture has multiplied the colours with their opacity; the ground behind them is black.
	float all = c.a + dark * (1. - c.a);
	c.rgb *= mix(vec3(1.), uTint, mix(uLook.z, uLook.w, UV.y)) / max(all, 1. / 255.);
	// The incoming opacity is that of the part and of the whole interface while they fade.
	COLOR = vec4(c.rgb, all * mix(uStrength.x, uStrength.y, UV.y) * COLOR.a);
}
