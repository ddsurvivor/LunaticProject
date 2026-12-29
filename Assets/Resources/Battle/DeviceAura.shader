Shader "Lunatic/Battle/DeviceAura"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        [HideInInspector] _RendererColor ("RendererColor", Color) = (1,1,1,1)
        [HideInInspector] _Flip ("Flip", Vector) = (1,1,1,1)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "CanUseSpriteAtlas"="True" }
        Cull Off ZWrite Off Blend One OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnitySprites.cginc"

            int _FloorCount;
            float4 _FloorX[16], _FloorZ[16]; // xyz 为地板坐标变换，X.w 为高度，Z.w 区分三角形和矩形。
            struct AuraVertex
            {
                float4 vertex : SV_POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
                float3 world : TEXCOORD1;
            };

            AuraVertex vert(appdata_t input)
            {
                v2f sprite = SpriteVert(input);
                AuraVertex o;
                o.vertex = sprite.vertex;
                o.uv = sprite.texcoord;
                o.color = sprite.color;
                o.world = mul(unity_ObjectToWorld, input.vertex).xyz;
                return o;
            }

            fixed4 frag(AuraVertex i) : SV_Target
            {
                float3 eye = UNITY_MATRIX_V[2].xyz;
                float2 slope = eye.xz / max(eye.y, 0.01);
                bool matched = false, inside = false;
                for (int k = 0; k < _FloorCount; k++)
                {
                    float dy = _FloorX[k].w - i.world.y;
                    if (dy < -0.75) continue;
                    // 同层取地板并集，高层按正交相机视线遮住下层特效。
                    bool upper = dy > 0.75;
                    float3 floorPos = float3(i.world.xz + (upper ? slope * dy : 0), 1);
                    float2 uv = float2(dot(_FloorX[k].xyz, floorPos), dot(_FloorZ[k].xyz, floorPos));
                    bool onFloor = _FloorZ[k].w > 0.5
                        ? min(uv.x, uv.y) >= -0.00001 && uv.x + uv.y <= 1.00001
                        : max(abs(uv.x), abs(uv.y)) <= 1;
                    if (upper && onFloor) discard;
                    matched = matched || !upper;
                    inside = inside || onFloor;
                }
                if (matched && !inside) discard;
                fixed4 c = SampleSpriteTexture(i.uv) * i.color;
                c.rgb *= c.a;
                return c;
            }
            ENDCG
        }
    }
}
