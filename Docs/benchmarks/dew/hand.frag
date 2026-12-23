#version 300 es
precision highp float;
layout(std140) uniform Frame { mat4 camera; mat4 model; vec3 eye; float time; float level; vec4 haze; };
in vec2 vUv;
in vec3 vNormal;
in float vHeight;
layout(location = 0) out vec4 result;
float hash(vec2 p) {
    vec3 q = fract(vec3(p.xyx) * 0.1031);
    q += dot(q, q.yzx + 33.33);
    return fract((q.x + q.y) * q.z);
}
float noise(vec2 p) {
    vec2 i = floor(p), f = fract(p);
    vec2 u = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), u.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), u.x), u.y);
}
void main() {
    float relief = noise(vUv * 5.0);
    vec3 sea = mix(vec3(0.2, 0.666667, 1.0), vec3(0.0, 0.133333, 0.266667), vUv.y);
    sea = mix(sea, vec3(1.0), clamp(vHeight * 2.0, 0.0, 1.0));
    sea = mix(sea, vec3(1.0), smoothstep(0.75, 0.9, noise((vUv + vec2(time * 0.02, 0.0)) * 40.0)));
    float ground = relief + noise(vUv * 60.0) * 0.15;
    vec3 land = mix(vec3(0.85098, 0.768627, 0.560784), vec3(0.356863, 0.54902, 0.227451), smoothstep(0.5, 0.6, ground));
    land = mix(land, vec3(0.490196, 0.454902, 0.407843), smoothstep(0.68, 0.78, ground));
    vec3 color = mix(sea, land, smoothstep(level, level + 0.04, relief));
    color *= 0.35 + 0.65 * max(dot(normalize(vNormal), normalize(vec3(0.4, 0.8, 0.3))), 0.0);
    float far = clamp(1.0 - vUv.y, 0.0, 1.0);
    color = mix(color, haze.rgb, far * far * 0.35);
    result = vec4(color, 1.0);
}
