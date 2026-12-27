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
#define BARREL_ITER 10
#define BARREL_AMP 0.5
#define BARREL_DIFF 0.5
#define lofi(x,d) (floor((x)/(d))*(d))
#define PI 3.14159265
#define saturate(i) clamp(i,0.,1.)

const float blurSize = 4.0 / 512.0;

varying vec2 v_vTexcoord;
varying vec4 v_vColour;

// ---- bunch of uniforms for controlling the main efects

uniform float uBarrelAmp;
uniform float uGrayAmp;
uniform float uVigAmp;
uniform float uFishAmp;
uniform float uHDistortAmp;
uniform float uVDistortAmp;
uniform float aberrationx;
uniform float aberrationy;
uniform float abX;
uniform float abY;
uniform float time;
uniform float bloom;
uniform float fx_inv;

//these from supanova
uniform sampler2D samplerRandom;
uniform float stime;
uniform float glitchAmp;
uniform float uHnoise;
//these are from _
uniform vec4 twist1;
uniform vec4 twist2;
uniform vec4 twist3;
uniform vec4 twist4;
uniform vec3 tanm;
uniform vec3 sinm;
uniform vec3 cosm;
uniform vec2 move;

// ---- bunch of funcs that get used in the main effects

float gray(vec3 rgb) {
    return 0.299 * rgb.r + 0.587 * rgb.g + 0.114 * rgb.b;
}

float rand(vec2 co) {
    return fract(sin(dot(co.xy, vec2(12.9898, 78.233))) * 43758.5453);
}

// Match the runner's texel selection near barrel boundaries. Native tan
// rounds differently from the sin/cos quotient on Metal.
float barrelTan(float angle) {
    return sin(angle) / cos(angle);
}

vec3 barrelColor(float amp, vec2 uv) {
    float corn = length(vec2(0.5));
    float a = min(3.0 * sqrt(amp), corn * PI);
    float zoom = corn / (barrelTan(corn * a) + corn);
    vec2 p = saturate(
        (uv + normalize(uv - 0.5) * barrelTan(length(uv - 0.5) * a)) * zoom +
        0.5 * (1.0 - zoom)
    );

    //aberration
    if (aberrationx == 0.0 && aberrationy == 0.0)
        return texture2D(gm_BaseTexture, p).rgb;

    float r = texture2D(gm_BaseTexture, vec2(p.x + .02 * aberrationx, p.y + .02 * aberrationy)).r;
    float g = texture2D(gm_BaseTexture, p).g;
    float b = texture2D(gm_BaseTexture, vec2(p.x - .02 * aberrationx, p.y - .02 * aberrationy)).b;
    return vec3(r, g, b);
}

vec3 barrelBlend(vec2 uv) {
    vec3 tex = vec3(0.0);
    float testBarrel = max(uBarrelAmp, 0.0);

    //barrel
    for (int i = 0; i < BARREL_ITER; i ++) {
        float fi = (float(i) + 0.5) / float(BARREL_ITER);
        vec3 a = saturate(vec3(
            1.0 - 3.0 * abs(1.0 / 6.0 - fi),
            1.0 - 3.0 * abs(1.0 / 2.0 - fi),
            1.0 - 3.0 * abs(5.0 / 6.0 - fi)
        )) / float(BARREL_ITER) * 4.0;
        vec3 b = vec3(1.0 / float(BARREL_ITER));
        tex += mix(b, a, smoothstep(0.0, 0.2, testBarrel)) * barrelColor(
            BARREL_AMP * testBarrel + BARREL_DIFF * testBarrel * fi, uv
        );
    }

    return tex;
}

vec4 chromaticAberration(float abx, float aby, vec2 uv) {
    if (abx == 0.0 && aby == 0.0)
        return vec4(0);

    vec3 center = texture2D(gm_BaseTexture, fract(uv)).rgb;
    float r = texture2D(gm_BaseTexture, fract(uv + vec2(0.02 * abx, 0.02 * aby))).r;
    float g = texture2D(gm_BaseTexture, fract(uv)).g;
    float b = texture2D(gm_BaseTexture, fract(uv - vec2(0.02 * abx, 0.02 * aby))).b;
    return vec4(r - center.r, g - center.g, b - center.b, 1.0);
}

//these from supernova

float fractSin(float x) {
    return fract(127.461 * sin(228.671 * x));
}

vec2 glitchDeform(vec2 uv) {
    vec2 sum = vec2(0.0);
    float p = 1.0;
    if (glitchAmp != 0.0) {
        for (int i = 0; i < 4; i ++) {
            p *= 0.4;
            vec2 v = vec2(0.0, lofi(uv.y, 0.2 * p));
            float modOffset = fractSin(v.y);
            v.x = lofi(uv.x + modOffset, p) - modOffset;
            vec4 tex = texture2D(samplerRandom, fract(v + 0.1 * (time + stime)));
            sum += mix(1.0 - glitchAmp, 1.0, p) < tex.z ? (tex.xy - 0.5) * p : vec2(0.0);
        }
    }
    sum.x += 0.0 != uHnoise
        ? uHnoise * (texture2D(samplerRandom, vec2(uv.y, fract(0.2 * time))).x - 0.5)
        : 0.0;
    return sum;
}

//from _

//original effect t. daikyi & fms_cat, modified by TaroNuke
vec2 spiralWarp(vec2 p, vec2 o, float a, float d) {
    p.x = p.x - o.x;
    // Do not fuse this origin subtraction into the later translation: even
    // sub-texel differences affect the hash used by HDistort.
    precise float relativeY = p.y - o.y;
    p.y = relativeY;
    float maxdist = d;
    float r = length(p);//length(p * vec2(1,(imageSize.y/imageSize.x)));
    // 6222's zero-angle UV probe keeps the origin subtraction/addition,
    // but not the polar round trip. Returning the original UV also breaks HDistort.
    if (r == 0.0 || d <= 0.0 || r > d || a == 0.0) return p + o;
    float theta = mix(atan(p.y, p.x) + ((1.0 / (r * r)) * a * 0.05), atan(p.y, p.x), r / maxdist);

    float x = r * cos(theta);
    float y = r * sin(theta);

    return vec2(x + o.x, y + o.y);
}

vec2 twistWarp(vec2 uv, vec4 twist) {
    return spiralWarp(uv, vec2(twist.x, 1.0 - twist.y), twist.z, twist.a);
}

vec2 waveWarp(vec2 uv) {
    uv.x += (sinm.y == 0.0) ? 0.0 : sinm.x * (sin((8.0 * (1.0 - uv.y) * (1.0 / sinm.y)) + sinm.z * PI * 2.0) * 0.06);
    uv.y += (cosm.y == 0.0) ? 0.0 : cosm.x * (cos((8.0 * uv.x * (1.0 / cosm.y)) + cosm.z * PI * 2.0) * 0.06);
    uv.x += (tanm.y == 0.0) ? 0.0 : tanm.x * (tan((8.0 * (1.0 - uv.y) * (1.0 / tanm.y)) + tanm.z * PI * 2.0) * 0.06);
    return uv;
}

vec2 distortWarp(vec2 uv) {
    //glitchlines
    // Center before scaling. Subtracting half the amplitude from uv first
    // changes nearest-texel ties on the uninstrumented 6222 shader.
    uv.x += (rand(vec2(uv.y, time)) - 0.5) * uHDistortAmp;
    uv.y = uv.y - (uVDistortAmp / 2.0) + (rand(vec2(uv.x, time)) * uVDistortAmp);
    return uv;
}

vec2 fishEyeWarp(vec2 uv) {
    //fisheye
    uv -= 0.5;
    uv *= 1.0 - uFishAmp / 2.0;

    float r = sqrt(dot(uv, uv));
    uv *= 1.0 + r * uFishAmp;
    uv += 0.5;
    return uv;
}

vec3 colorGrade(vec3 tex, vec2 uv, vec2 resolution) {
    //grayscale
    vec3 grayOut = vec3(gray(tex.rgb));
    tex = mix(tex, grayOut, uGrayAmp);

    //vig
    vec2 fragCoord = uv * resolution;
    vec3 coli = tex.xyz;

    float len = length(fragCoord - resolution * 0.5) / resolution.x;
    coli -= uVigAmp * vec3(0.1, 0.3, 0.3) * len;

    //instagram
    coli = mix(
        coli,
        vec3(
            smoothstep(0.0, 1.0, coli.x),
            smoothstep(0.2, 0.8, coli.y),
            smoothstep(-0.1, 1.1, coli.z)
        ),
        uVigAmp
    );

    return coli;
}

vec4 bloomSamples(vec2 uv) {
    vec4 sum = vec4(0.0);
    if (bloom != 0.0) {
        sum += texture2D(gm_BaseTexture, vec2(uv.x - 4.0 * blurSize, uv.y)) * 0.05;
        sum += texture2D(gm_BaseTexture, vec2(uv.x - 3.0 * blurSize, uv.y)) * 0.09;
        sum += texture2D(gm_BaseTexture, vec2(uv.x - 2.0 * blurSize, uv.y)) * 0.12;
        sum += texture2D(gm_BaseTexture, vec2(uv.x - blurSize, uv.y)) * 0.15;
        sum += texture2D(gm_BaseTexture, vec2(uv.x, uv.y)) * 0.16;
        sum += texture2D(gm_BaseTexture, vec2(uv.x + blurSize, uv.y)) * 0.15;
        sum += texture2D(gm_BaseTexture, vec2(uv.x + 2.0 * blurSize, uv.y)) * 0.12;
        sum += texture2D(gm_BaseTexture, vec2(uv.x + 3.0 * blurSize, uv.y)) * 0.09;
        sum += texture2D(gm_BaseTexture, vec2(uv.x + 4.0 * blurSize, uv.y)) * 0.05;

        sum += texture2D(gm_BaseTexture, vec2(uv.x, uv.y - 2.0 * blurSize)) * 0.12;
        sum += texture2D(gm_BaseTexture, vec2(uv.x, uv.y - blurSize)) * 0.15;
        sum += texture2D(gm_BaseTexture, vec2(uv.x, uv.y)) * 0.16;
        sum += texture2D(gm_BaseTexture, vec2(uv.x, uv.y + blurSize)) * 0.15;
        sum += texture2D(gm_BaseTexture, vec2(uv.x, uv.y + 2.0 * blurSize)) * 0.12;
    }
    return sum;
}

// ---- main

void main() {
    vec2 uv = twistWarp(v_vTexcoord, twist1);
    uv = twistWarp(uv, twist2);
    uv = twistWarp(uv, twist3);
    uv = twistWarp(uv, twist4);

    uv += glitchDeform(uv);
    uv = waveWarp(uv);

    vec2 resolution = vec2(320.0, 180.0);

    uv = distortWarp(uv);
    uv = fishEyeWarp(uv);

    vec2 res = resolution;
    uv = clamp(uv, 1.0 / res, (res - 1.0) / res);
    uv = fract(uv + move);

    vec3 tex = barrelBlend(uv);
    vec3 coli = colorGrade(tex, uv, resolution);

    vec4 sum = bloomSamples(v_vTexcoord);
    vec4 abApd = chromaticAberration(abX, abY, uv);
    gl_FragColor = (sum * bloom * .7) + vec4(coli, 1.0) + abApd;
    gl_FragColor.rgb = mix(gl_FragColor.rgb, vec3(1.0) - gl_FragColor.rgb, fx_inv);
}
