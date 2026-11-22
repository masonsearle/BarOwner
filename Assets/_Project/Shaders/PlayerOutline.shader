// Inverted-hull outline for players (their floating hands and body), so they stand out from the NPCs in a busy
// pub. Drawn as an extra renderer behind the real one: the mesh pushed out along its normals by _Width metres
// (world space, so a hand and a body get the same line), front faces culled, flat _OutlineColor.
// Only the outer edge: the hull is also pushed _DepthPush metres away from the camera (along the view ray, so it
// stays the same shape on screen), which tucks it behind the player's own surface everywhere except round the
// silhouette, so no lines round a nose, glasses, an apron or a chin.
Shader "BarOwner/PlayerOutline"
{
    Properties
    {
        _OutlineColor ("Outline Colour", Color) = (1, 0.6, 0.2, 1)
        _Width ("Width (m)", Float) = 0.008
        _DepthPush ("Push behind (m)", Float) = 0.15
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry+10" }

        Pass
        {
            Name "Outline"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Cull Front
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _OutlineColor;
                float _Width;
                float _DepthPush;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = normalize(TransformObjectToWorldNormal(input.normalOS));
                // Thicker with distance (up to 3x at 6 m and beyond) so a player across the pub still reads.
                float distanceScale = clamp(distance(positionWS, GetCameraPositionWS()) / 2.0, 1.0, 3.0);
                positionWS += normalWS * _Width * distanceScale;
                float3 fromCamera = positionWS - GetCameraPositionWS();
                positionWS += normalize(fromCamera) * _DepthPush;
                output.positionCS = TransformWorldToHClip(positionWS);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                return _OutlineColor;
            }
            ENDHLSL
        }
    }
    FallBack Off
}
