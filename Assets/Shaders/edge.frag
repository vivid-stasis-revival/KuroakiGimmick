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
//
// Simple passthrough fragment shader
//
varying vec2 v_vTexcoord;
varying vec4 v_vColour;

uniform float gm_pPreMultiplyAlpha;
uniform float g_Threshold;
uniform vec2 gm_pSurfaceDimensions;

void main()
{
	highp vec2 fragcoord = v_vTexcoord * gm_pSurfaceDimensions;
	fragcoord.x = floor(fragcoord.x) + 0.5;
	fragcoord.y = floor(fragcoord.y) + 0.5;
	
	vec4 texcol = texture2D( gm_BaseTexture, fragcoord / gm_pSurfaceDimensions);
	vec4 texcol_right = texture2D( gm_BaseTexture, vec2(fragcoord.x + 1.0, fragcoord.y) / gm_pSurfaceDimensions );
	vec4 texcol_down = texture2D( gm_BaseTexture, vec2(fragcoord.x, fragcoord.y + 1.0) / gm_pSurfaceDimensions );

	vec4 diffx = abs(texcol_right - texcol);
	vec4 diffy = abs(texcol_down - texcol);	
	diffx -= g_Threshold;
	diffy -= g_Threshold;
	diffx *= 1.0 / max(0.000001, 1.0 - g_Threshold);
	diffy *= 1.0 / max(0.000001, 1.0 - g_Threshold);
	
	vec4 outcol = max(diffx, diffy);

	if (gm_pPreMultiplyAlpha > 0.0)
	{
		outcol.a = max(outcol.a, max(outcol.r, max(outcol.g, outcol.b)));
	}
	else
	{
		outcol.a = 1.0;
	}
	
	gl_FragColor = outcol;
}
