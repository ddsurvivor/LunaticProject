int _FloorCount;
float4 _FloorX[16], _FloorZ[16]; // xyz 为地板坐标变换，X.w 为高度，Z.w 区分三角形和矩形。

float ClipDeviceFloor(float3 world)
{
    float surfaceY = world.y;
    float3 eye = UNITY_MATRIX_V[2].xyz;
    float2 slope = eye.xz / max(eye.y, 0.01);
    bool matched = false, inside = false;
    for (int k = 0; k < _FloorCount; k++)
    {
        float dy = _FloorX[k].w - world.y;
        if (dy < -0.75) continue;
        // 同层取地板并集，高层按正交相机视线遮住下层特效。
        bool upper = dy > 0.75;
        float3 floorPos = float3(world.xz + (upper ? slope * dy : 0), 1);
        float2 uv = float2(dot(_FloorX[k].xyz, floorPos), dot(_FloorZ[k].xyz, floorPos));
        bool onFloor = _FloorZ[k].w > 0.5
            ? min(uv.x, uv.y) >= -0.00001 && uv.x + uv.y <= 1.00001
            : max(abs(uv.x), abs(uv.y)) <= 1;
        if (upper && onFloor) discard;
        if (onFloor) surfaceY = _FloorX[k].w;
        matched = matched || !upper;
        inside = inside || onFloor;
    }
    if (matched && !inside) discard;
    return surfaceY;
}
