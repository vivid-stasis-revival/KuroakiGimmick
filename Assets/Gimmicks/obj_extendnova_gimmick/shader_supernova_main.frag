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
// The Effect
//
varying vec2 v_vTexcoord;
varying vec4 v_vColour;

#define saturate(x) clamp(x,0.,1.)
#define lofi(x,d) (floor((x)/(d))*(d))
#define PI 3.1415927

uniform sampler2D samplerRandom;
uniform float time;
uniform float stime;
uniform float glitchAmp;

uniform vec4 twist1;
uniform vec4 twist2;
uniform vec4 twist3;
uniform vec4 twist4;

uniform vec2 move;

uniform vec3 tanm;
uniform vec3 sinm;
uniform vec3 cosm;

uniform float fish;
uniform float uHnoise;

uniform float aberrationx;
uniform float aberrationy;

float fractSin( float x ) {
  return fract( 127.461 * sin( 228.671 * x ) );
}

vec2 doDeform( vec2 uv ) {
  vec2 sum = vec2( 0.0 );
  float p = 1.0;
  if ( glitchAmp != 0.0 ) {
    for ( int i = 0; i < 4; i ++ ) {
      p *= 0.4;
      vec2 v = vec2( 0.0, lofi( uv.y, 0.2 * p ) );
      float modOffset = fractSin( v.y );
      v.x = lofi( uv.x + modOffset, p ) - modOffset;
      vec4 tex = texture2D( samplerRandom, fract( v + 0.1 * (time+stime) ) );
      sum += mix( 1.0 - glitchAmp, 1.0, p ) < tex.z ? ( tex.xy - 0.5 ) * p : vec2( 0.0 );
    }
  }
  sum.x += 0.0 != uHnoise
    ? uHnoise * ( texture2D( samplerRandom, vec2( uv.y, fract( 0.2 * time ) ) ).x - 0.5 )
    : 0.0;
  return sum;
}

//original effect t. daikyi & fms_cat, modified by TaroNuke
vec2 Spiral( vec2 p, vec2 o, float a, float d)
{
    p.x=p.x-o.x;
    p.y=p.y-o.y;
	float maxdist = d;
    if (d <= 0.0 || a == 0.0) return p + o;
    float r = length(p);//length(p * vec2(1,(imageSize.y/imageSize.x)));
    float theta = mix(atan(p.y, p.x) + ((1.0/max(r*r,0.000001))*a*0.05), atan(p.y, p.x), r/maxdist);
	
    float x = r * cos(theta);
    float y = r * sin(theta);
	
	if (r > maxdist)
	{
		x = p.x;
		y = p.y;
	}
	
    return vec2(x+o.x, y+o.y);
}

void main() {

	vec2 uv = Spiral(Spiral(Spiral(Spiral(v_vTexcoord, 
					vec2(twist1.x,1.0-twist1.y), twist1.z, twist1.a),
					vec2(twist2.x,1.0-twist2.y), twist2.z, twist2.a),
					vec2(twist3.x,1.0-twist3.y), twist3.z, twist3.a),
					vec2(twist4.x,1.0-twist4.y), twist4.z, twist4.a);
					
  
	vec2 deform = doDeform( uv );
  
	uv.x += sinm.x*(sin((8.0*(1.0-uv.y)*(1.0/sinm.y)) + sinm.z * PI * 2.0)*0.06);
	uv.y += cosm.x*(cos((8.0*uv.x*(1.0/cosm.y)) + cosm.z * PI * 2.0)*0.06);
	uv.x += tanm.x*(tan((8.0*(1.0-uv.y)*(1.0/tanm.y)) + tanm.z * PI * 2.0)*0.06);
	
	//fisheye
	uv -= 0.5;
	uv *= 1.0 - fish / 2.0;

	float r = sqrt(dot(uv,uv));
	uv *= 1.0 + r * fish;
	uv += 0.5;
	
	uv += move;
  
	if( uv.x < 0.0 || uv.y < 0.0 ){
		discard;
	}

	vec3 tex = vec3(
        texture2D( gm_BaseTexture,  fract( uv + 0.6 * deform + vec2(.02*aberrationx,.02*aberrationy) ) ).x,
        texture2D( gm_BaseTexture,  fract( uv + 0.8 * deform ) ).y,
        texture2D( gm_BaseTexture,  fract( uv +       deform - vec2(.02*aberrationx,.02*aberrationy) ) ).z
    );

	vec3 col = tex;

	gl_FragColor = vec4( col, 1.0 );
}
