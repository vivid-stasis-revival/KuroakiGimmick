precision mediump float;
#define LOWPREC lowp
// Uniforms look like they're shared between vertex and fragment shaders in GLSL, so we have to be careful to avoid name clashes

uniform sampler2D gm_BaseTexture;

uniform bool gm_PS_FogEnabled;
uniform vec4 gm_FogColour;
uniform bool gm_AlphaTestEnabled;
uniform float gm_AlphaRefValue;

void DoAlphaTest(vec4 SrcColour)
{
	if (gm_AlphaTestEnabled)
	{
		if (SrcColour.a <= gm_AlphaRefValue)
		{
			discard;
		}
	}
}

void DoFog(inout vec4 SrcColour, float fogval)
{
	if (gm_PS_FogEnabled)
	{
		SrcColour = mix(SrcColour, gm_FogColour, clamp(fogval, 0.0, 1.0)); 
	}
}

#define _YY_GLSLES_ 1
varying vec2 v_vTexcoord;
varying vec4 v_vColour;

uniform float xspd;
uniform float xamp;
uniform float xperiod;
uniform float yspd;
uniform float yamp;
uniform float yperiod;

uniform float ct;
uniform float ft;
uniform float cb;
uniform float fb;
uniform float cl;
uniform float fl;
uniform float cr;
uniform float fr;

uniform float Time;
uniform vec2 Texel;

void main()
{
	vec2 uv = v_vTexcoord;
	
	float alp = 
		clamp( (uv.y - ct) * (1.0/max(ft,0.0001)) ,0.0,1.0)
		* clamp( ((1.0 - cb) - uv.y) * (1.0/max(fb,0.0001)) ,0.0,1.0)
		* clamp( (uv.x - cl) * (1.0/max(fl,0.0001)) ,0.0,1.0)
		* clamp( ((1.0- cr) - uv.x) * (1.0/max(fr,0.0001)) ,0.0,1.0);
	
    float xWave = sin(Time*xspd*3.1415927 + 180.0*3.1415927*v_vTexcoord.y*(1.0/xperiod)) * (xamp*Texel.x);
    float yWave = cos(Time*yspd*3.1415927 + 180.0*3.1415927*v_vTexcoord.x*(1.0/yperiod)) * (yamp*Texel.y);
	
	// The viewer's transparent field texture has premultiplied RGB.
    // Unpremultiply before vertex alpha and crop fades; blend only once.
    vec4 col = texture2D(gm_BaseTexture, v_vTexcoord + vec2(xWave, yWave));
    if (col.a > 0.0) col.rgb /= col.a;
    col *= v_vColour;
	
	col.a *= alp;
	
    gl_FragColor = col;
}
