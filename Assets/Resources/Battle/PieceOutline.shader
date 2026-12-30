Shader "Lunatic/Battle/PieceOutline"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite", 2D) = "white" {}
        _OutlineColor ("Outline", Color) = (1,0.714,0.196,1)
        _OutlineWidth ("Solid pixels at 1080p", Range(0,5)) = 2
        _GlowWidth ("Outer radius at 1080p", Range(0,10)) = 4
        _GlowAlpha ("Glow opacity", Range(0,1)) = 0.25
        [HideInInspector] _UVRect ("Sprite UV", Vector) = (0,0,1,1)
        [HideInInspector] _ZTest ("Depth test", Float) = 4
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "DisableBatching"="True" }
        Blend One OneMinusSrcAlpha
        Cull Off
        ZWrite Off
        ZTest [_ZTest]
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize, _UVRect;
            half4 _OutlineColor;
            float _OutlineWidth, _GlowWidth, _GlowAlpha;

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 radius : TEXCOORD1;
            };

            Varyings vert(float4 vertex : POSITION)
            {
                Varyings o;
                float scale = _ScreenParams.y / 1080.0;
                float solid = clamp(_OutlineWidth * scale, 1.5, 5.0);
                o.radius = float2(solid, max(solid, _GlowWidth * scale));

                // 用投影后两轴的垂直间距扩展矩形，倾斜视角下也为外圈留足空间。
                float4 p = UnityObjectToClipPos(vertex);
                float4 x = UnityObjectToClipPos(vertex + float4(1,0,0,0));
                float4 y = UnityObjectToClipPos(vertex + float4(0,1,0,0));
                float2 dx = (x.xy / x.w - p.xy / p.w) * _ScreenParams.xy * 0.5;
                float2 dy = (y.xy / y.w - p.xy / p.w) * _ScreenParams.xy * 0.5;
                float area = abs(dx.x * dy.y - dy.x * dx.y);
                float2 padding = (o.radius.y + 1) * float2(length(dy), length(dx)) / max(area, 0.001);
                vertex.xy += sign(vertex.xy) * padding;
                o.position = UnityObjectToClipPos(vertex);
                o.uv = lerp(_UVRect.xy, _UVRect.zw, vertex.xy + 0.5);
                return o;
            }

            half alphaAt(float2 uv, float2 dx, float2 dy)
            {
                // 帧外视为透明，并将双线性采样限制在当前帧的像素中心内。
                float2 edge = _MainTex_TexelSize.xy * 0.5;
                float2 safeUV = clamp(uv, _UVRect.xy + edge, _UVRect.zw - edge);
                half alpha = tex2Dgrad(_MainTex, safeUV, dx, dy).a;
                return all(uv >= _UVRect.xy) && all(uv <= _UVRect.zw) ? alpha : 0;
            }

            half ring(float2 uv, float2 dx, float2 dy, float radius)
            {
                float2 x = dx * radius, y = dy * radius;
                float2 a = (x + y) * 0.70710678, b = (x - y) * 0.70710678;
                half m = max(alphaAt(uv+x,dx,dy), alphaAt(uv-x,dx,dy));
                m = max(m, max(alphaAt(uv+y,dx,dy), alphaAt(uv-y,dx,dy)));
                m = max(m, max(alphaAt(uv+a,dx,dy), alphaAt(uv-a,dx,dy)));
                m = max(m, max(alphaAt(uv+b,dx,dy), alphaAt(uv-b,dx,dy)));
                // 抑制透明背景上的微弱残留，避免扩张成孤立亮点。
                return m * smoothstep(0.08, 0.25, m);
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 dx = ddx(i.uv), dy = ddy(i.uv);
                half body = alphaAt(i.uv, dx, dy);
                if (body >= 1 || _OutlineWidth <= 0) return 0;
                half solid = max(ring(i.uv, dx, dy, i.radius.x * 0.5), ring(i.uv, dx, dy, i.radius.x));
                half glow = ring(i.uv, dx, dy, i.radius.y);
                // 本体由原 SpriteRenderer 绘制，此层只输出预乘透明度的新增轮廓。
                half alpha = (saturate(solid - body) + _GlowAlpha * saturate(glow - max(body, solid))) * _OutlineColor.a;
                return half4(_OutlineColor.rgb * alpha, alpha);
            }
            ENDCG
        }
    }
}
