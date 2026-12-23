#version 300 es
precision highp float;
layout(std140) uniform Frame { mat4 camera; mat4 model; vec3 eye; float time; float level; vec4 haze; };
layout(location = 0) in vec3 place;
layout(location = 1) in vec3 direction;
layout(location = 2) in vec2 corner;
out vec2 vUv;
out vec3 vNormal;
out float vHeight;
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
    float relief = noise(corner * 5.0);
    float height = sin(place.x * 4.0 + time) * 0.08;
    vec3 sea = place + vec3(0.0, height, 0.0);
    vec3 land = place + vec3(0.0, relief * 0.2, 0.0);
    vec3 at = mix(sea, land, smoothstep(level, level + 0.04, relief));
    vUv = corner;
    vNormal = mat3(model) * direction;
    vHeight = height;
    gl_Position = camera * (model * vec4(at, 1.0));
}
