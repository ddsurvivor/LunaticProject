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
        Cull Off ZWrite Off ZTest Always Blend One OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnitySprites.cginc"

            #include "DeviceAuraFloors.cginc"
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
                ClipDeviceFloor(i.world);
                fixed4 c = SampleSpriteTexture(i.uv) * i.color;
                c.rgb *= c.a;
                return c;
            }
            ENDCG
        }
    }
}
