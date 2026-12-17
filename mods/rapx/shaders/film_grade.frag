#version {VERSION}
#ifdef GL_ES
precision mediump float;
#endif

// RedAlert Project X - the map's film look (PxFilmGrade), the last pass over the world view: a gentle colour grade
// and a soft vignette, like a graded film print. In order: exposure; split toning (the shadows lean one way, the
// highlights another, the way a colourist grades a scene); saturation; a soft S-curve for a little contrast that
// never clips; a vignette that falls off slowly and takes the map's own shadow colour instead of grey; and a whisper
// of moving film grain in the mid-tones. Black stays black (the shroud is untouched) and nothing is blurred.

uniform sampler2D WorldTexture;
uniform vec2 ViewSize;      // visible view in buffer pixels
uniform float Time;         // seconds

uniform float Exposure;     // 1 = as painted
uniform float Contrast;     // 0-1: how much of the S-curve
uniform float Pivot;        // mid-grey the S-curve turns round
uniform float Saturation;   // 1 = as painted
uniform vec3 Shadows;       // multiplier in the shadows ...
uniform vec3 Highlights;    // ... and in the highlights
uniform float Vignette;     // 0-1: darkening in the far corners
uniform float VignetteSize; // where the fall-off starts (0 = the centre, 1 = the corner)
uniform vec3 VignetteColor; // what the corners sink towards
uniform float Grain;        // grain amplitude

out vec4 fragColor;

const vec3 Luma = vec3(0.2126, 0.7152, 0.0722);

float Hash(vec2 p)
{
	vec3 p3 = fract(vec3(p.xyx) * 0.1031);
	p3 += dot(p3, p3.yzx + 33.33);
	return fract((p3.x + p3.y) * p3.z);
}

void main()
{
	vec2 fc = gl_FragCoord.xy;
	vec2 bufferSize = vec2(textureSize(WorldTexture, 0));
	vec4 src = texture(WorldTexture, fc / bufferSize);
	vec3 c = src.rgb * Exposure;

	// Split toning, weighted by brightness
	float l = dot(c, Luma);
	c *= mix(Shadows, Highlights, smoothstep(0.08, 0.75, l));

	// Saturation round the new brightness
	l = dot(c, Luma);
	c = max(mix(vec3(l), c, Saturation), 0.0);

	// Soft S-curve: steeper through the mid-tones, rolling off gently at both ends, never clipping
	vec3 x = clamp(c, 0.0, 1.0);
	vec3 lo = Pivot * pow(x / Pivot, vec3(1.0 + Contrast));
	vec3 hi = 1.0 - (1.0 - Pivot) * pow((1.0 - x) / (1.0 - Pivot), vec3(1.0 + Contrast));
	c = mix(lo, hi, step(Pivot, x));

	// Vignette: a slow, round fall-off (corrected for the wide view) into the map's shadow colour
	vec2 uv = fc / max(ViewSize, vec2(1.0)) - 0.5;
	uv.x *= ViewSize.x / max(ViewSize.y, 1.0) * 0.5625;
	float r = length(uv) * 1.41421;
	float v = Vignette * smoothstep(VignetteSize, 1.25, r);
	c = mix(c, c * VignetteColor, v);

	// Film grain: changes 24 times a second, strongest in the mid-tones, none in black
	if (Grain > 0.0)
	{
		float frame = floor(Time * 24.0);
		float g = Hash(fc + frame * vec2(37.0, 17.0)) + Hash(fc * 1.7 - frame * vec2(11.0, 29.0)) - 1.0;
		l = dot(c, Luma);
		c += g * Grain * 4.0 * l * (1.0 - l);
	}

	fragColor = vec4(clamp(c, 0.0, 1.0), src.a);
}
