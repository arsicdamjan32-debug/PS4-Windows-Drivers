// SPDX-License-Identifier: MIT
// A full-screen triangle with a gradient and two exact integer patterns.
float4 vs(uint id:SV_VertexID):SV_POSITION {
    return float4(id==1?3:-1, id==2?-3:1, 0, 1);
}
float4 ps(float4 p:SV_POSITION):SV_TARGET {
    return float4(p.x/1280.0,p.y/720.0,0.5,1.0);
}
float4 tiles(float4 p:SV_POSITION):SV_TARGET {
    uint x=(uint)p.x, y=(uint)p.y;
    uint high=(x>>8) | ((y>>8)<<3);
    return float4(x & 255, y & 255, high ^ 165, 255) / 255.0;
}
float4 inverse(float4 p:SV_POSITION):SV_TARGET {
    uint x=(uint)p.x, y=(uint)p.y;
    uint high=(x>>8) | ((y>>8)<<3);
    return float4((x & 255)^255, (y & 255)^255, high ^ 90, 255) / 255.0;
}
