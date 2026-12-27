// SPDX-License-Identifier: MIT
#version 450
layout(push_constant) uniform Params { uint mask; } frame;
layout(location=0) out vec4 color;
void main() {
    uvec2 p = uvec2(gl_FragCoord.xy);
    uint high = (p.x >> 8) | ((p.y >> 8) << 3);
    uvec3 rgb = uvec3(p.x & 255u, p.y & 255u, high ^ 165u) ^ frame.mask;
    color = vec4(rgb, 255u) / 255.0;
}
