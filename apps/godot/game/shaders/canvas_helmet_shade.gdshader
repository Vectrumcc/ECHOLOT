shader_type canvas_item;
render_mode unshaded, blend_disabled;
// The soft dark ground behind the letters in the helmet (game/Ui/HelmetPart.cs): their picture, blurred into a small copy. Drawn only when
// the letters have changed, so it may read many points. They lie on a spiral, or thin lines would fall between them.
uniform sampler2D uPage : filter_linear, repeat_disable;
uniform vec2 uWide = vec2(0.);  // how far it reaches, in parts of the picture

const int POINTS = 64;

void fragment() {
	float sum = 0., all = 0.;
	for (int i = 0; i < POINTS; i++) {
		float r = sqrt((float(i) + .5) / float(POINTS)), a = float(i) * 2.399963;
		// Dark close to the letters, and a wide faint rest.
		float w = exp(-r * r * 14.) + .10 * (1. - r);
		sum += w * texture(uPage, UV + vec2(cos(a), sin(a)) * r * uWide).a;
		all += w;
	}
	COLOR = vec4(0., 0., 0., .86 * (1. - exp(-6. * sum / all)));
}
