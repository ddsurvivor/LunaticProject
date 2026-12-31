Shader "Lunatic/Battle/DeviceRange"
{
    Properties { _MainTex ("Texture", 2D) = "white" {} }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Cull Off ZWrite Off Blend SrcAlpha OneMinusSrcAlpha
        CGINCLUDE
        #pragma target 3.0
        #include "UnityCG.cginc"
        #include "DeviceAuraFloors.cginc"
        int _NoStrikeCount;
        float4x4 _NoStrikeBoxes[16];
        sampler2D _MainTex;
        float _Dash, _Flow, _Soft, _FillOnly, _LunaticThreatTime;
        fixed4 _DiscColor;
        struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; };
        struct v2f { float4 vertex : SV_POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; float3 world : TEXCOORD1; };
        v2f vert(appdata v) { v2f o; o.vertex=UnityObjectToClipPos(v.vertex); o.uv=v.uv; o.color=v.color; o.world=mul(unity_ObjectToWorld,v.vertex).xyz; return o; }
        fixed4 frag(v2f i) : SV_Target
        {
            float3 surface = i.world;
            surface.y = ClipDeviceFloor(i.world);
            // 只有轨道支援的独立材质设置禁区，装置范围保持原样。
            for (int k = 0; k < _NoStrikeCount; k++)
                if (all(abs(mul(_NoStrikeBoxes[k], float4(surface, 1)).xyz) <= 1)) discard;
            if (_DiscColor.a > 0)
            {
                float r = length(i.uv * 2 - 1);
                float pixel = max(fwidth(r), 0.0001);
                float edge = smoothstep(1 - 3 * pixel, 1 - pixel, r);
                return fixed4(_DiscColor.rgb, _DiscColor.a * lerp(0.24, 1, edge * (1-_FillOnly)) * saturate((1-r)/pixel));
            }
            fixed4 c = tex2D(_MainTex,i.uv)*i.color;
            #ifndef UNITY_COLORSPACE_GAMMA
            // LineRenderer 顶点色未经过材质颜色属性的线性转换。
            if (_Dash > 0 || _Flow > 0) c.rgb = GammaToLinearSpace(c.rgb);
            #endif
            if (_Dash > 0)
            {
                float phase = i.uv.x * _Dash;
                float aa = clamp(fwidth(phase), 0.01, 0.25);
                c.a *= 1 - smoothstep(0.29-aa, 0.29+aa, abs(frac(phase+0.25)-0.5));
            }
            // 范围线保留配置的总宽度，中心实线两侧平滑衰减。
            if (_Soft > 0)
            {
                float d = abs(i.uv.y * 2 - 1);
                c.a *= 1 - 0.88 * smoothstep(0.12, 0.38, d) - 0.12 * smoothstep(0.38, 1, d);
            }
            // 仇恨线从敌人起笔，白色亮段沿归一化弧长移向目标。
            if (_Flow > 0)
                c.rgb = lerp(c.rgb, 1, 1-smoothstep(0,0.12,abs(i.uv.x-frac(_LunaticThreatTime*0.7))));
            return c;
        }
        ENDCG
        Pass
        {
            ZTest Always
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            ENDCG
        }
    }
}
