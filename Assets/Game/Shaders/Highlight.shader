// A pulsing coloured shell over the part being pointed at, faint where something is in the way.
Shader "PlaneCrash/Highlight"
{
    Properties { _Color ("Colour", Color) = (1, 0.55, 0.05, 0.5) }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+20" "RenderPipeline" = "UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        float4 _Color;
        float4 vert(float4 position : POSITION) : SV_POSITION { return TransformObjectToHClip(position.xyz); }
        half4 shine(float strength) { return half4(_Color.rgb, _Color.a * strength * (0.8 + 0.2 * sin(_Time.y * 6.0))); }
        ENDHLSL

        Pass
        {
            Name "ThroughThings"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            ZTest Always
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            half4 frag() : SV_Target { return shine(0.28); }
            ENDHLSL
        }
        Pass
        {
            Name "InSight"
            Tags { "LightMode" = "UniversalForward" }
            ZTest LEqual
            Offset -2, -2
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            half4 frag() : SV_Target { return shine(1.0); }
            ENDHLSL
        }
    }
}
