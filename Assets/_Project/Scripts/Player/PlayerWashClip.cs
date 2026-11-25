using UnityEngine;

namespace BarOwner.Player
{
    /// <summary>
    /// The art chat's first-person glass wash (art pass 6, <c>Hands_WashGlass</c>, from Player_HandsWash.json): one
    /// glass in 1.1 s, looping. Positions and rotations are relative to the eye ("View": +X right, +Y up, +Z forward)
    /// with the sink's spray tip at <see cref="SprayTip"/>. The right hand holds the spray head (Fist) and rolls its
    /// wrist on each push; the left hand (Grip) dips a glass, pushes it up under the spray twice with a half-twist,
    /// flicks it and swings it over the drainer. Generated from the JSON; regenerate rather than hand-edit.
    /// </summary>
    public static class PlayerWashClip
    {
        public const float Length = 1.1f;
        /// <summary>The spray tip in the clip's eye space: anchor the clip there and the hands land on the real sink.</summary>
        public static readonly Vector3 SprayTip = new(0f, -0.20f, 0.55f);

        public readonly struct Frame
        {
            public readonly Vector3 RightPos, LeftPos, GlassPos;
            public readonly Quaternion RightRot, LeftRot, GlassRot;

            public Frame(Vector3 rp, Quaternion rr, Vector3 lp, Quaternion lr, Vector3 gp, Quaternion gr)
            {
                RightPos = rp; RightRot = rr; LeftPos = lp; LeftRot = lr; GlassPos = gp; GlassRot = gr;
            }
        }

        // 30 fps; the last frame equals the first, so sampling wraps seamlessly.
        private static readonly Frame[] Frames =
        {
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0868f, -0.0868f, 0.0076f, 0.9924f), new Vector3(-0.065f, -0.445f, 0.52f), new Quaternion(0.0f, 0.1305f, 0.0f, 0.9914f), new Vector3(-0.01f, -0.44f, 0.53f), new Quaternion(0.0f, 0.0f, 0.0f, 1.0f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0875f, -0.0862f, 0.0004f, 0.9924f), new Vector3(-0.064f, -0.4315f, 0.5221f), new Quaternion(0.0036f, 0.1305f, -0.0005f, 0.9914f), new Vector3(-0.009f, -0.4265f, 0.5321f), new Quaternion(0.0068f, 0.0205f, 0.0025f, 0.9998f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0889f, -0.0847f, -0.0168f, 0.9923f), new Vector3(-0.0615f, -0.3992f, 0.527f), new Quaternion(0.0122f, 0.1305f, -0.0016f, 0.9914f), new Vector3(-0.0065f, -0.3942f, 0.537f), new Quaternion(0.0239f, 0.0766f, 0.0058f, 0.9968f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0907f, -0.0828f, -0.0373f, 0.9917f), new Vector3(-0.0585f, -0.3608f, 0.533f), new Quaternion(0.0224f, 0.1305f, -0.003f, 0.9912f), new Vector3(-0.0035f, -0.3558f, 0.543f), new Quaternion(0.0452f, 0.1606f, 0.0031f, 0.986f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0921f, -0.0812f, -0.0545f, 0.9909f), new Vector3(-0.056f, -0.3285f, 0.5379f), new Quaternion(0.031f, 0.1305f, -0.0041f, 0.991f), new Vector3(-0.001f, -0.3235f, 0.5479f), new Quaternion(0.062f, 0.265f, -0.0091f, 0.9622f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0927f, -0.0806f, -0.0616f, 0.9905f), new Vector3(-0.055f, -0.315f, 0.54f), new Quaternion(0.0346f, 0.1304f, -0.0046f, 0.9908f), new Vector3(-0.0f, -0.31f, 0.55f), new Quaternion(0.0644f, 0.3818f, -0.0267f, 0.9216f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0912f, -0.0822f, -0.0437f, 0.9915f), new Vector3(-0.055f, -0.3228f, 0.54f), new Quaternion(0.0301f, 0.1305f, -0.004f, 0.991f), new Vector3(-0.0f, -0.3178f, 0.55f), new Quaternion(0.0495f, 0.5047f, -0.0341f, 0.8612f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0884f, -0.0852f, -0.0104f, 0.9924f), new Vector3(-0.055f, -0.3372f, 0.54f), new Quaternion(0.0218f, 0.1305f, -0.0029f, 0.9912f), new Vector3(-0.0f, -0.3322f, 0.55f), new Quaternion(0.0329f, 0.6269f, -0.028f, 0.7779f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0868f, -0.0868f, 0.0076f, 0.9924f), new Vector3(-0.055f, -0.345f, 0.54f), new Quaternion(0.0173f, 0.1305f, -0.0023f, 0.9913f), new Vector3(-0.0f, -0.34f, 0.55f), new Quaternion(0.0236f, 0.7368f, -0.0257f, 0.6752f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0884f, -0.0852f, -0.0104f, 0.9924f), new Vector3(-0.055f, -0.3372f, 0.54f), new Quaternion(0.0218f, 0.1305f, -0.0029f, 0.9912f), new Vector3(-0.0f, -0.3322f, 0.55f), new Quaternion(0.0247f, 0.8242f, -0.0345f, 0.5647f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0912f, -0.0822f, -0.0437f, 0.9915f), new Vector3(-0.055f, -0.3228f, 0.54f), new Quaternion(0.0301f, 0.1305f, -0.004f, 0.991f), new Vector3(-0.0f, -0.3178f, 0.55f), new Quaternion(0.0301f, 0.8888f, -0.0505f, 0.4545f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0927f, -0.0806f, -0.0616f, 0.9905f), new Vector3(-0.055f, -0.315f, 0.54f), new Quaternion(0.0346f, 0.1304f, -0.0046f, 0.9908f), new Vector3(-0.0f, -0.31f, 0.55f), new Quaternion(0.0239f, 0.9374f, -0.0655f, 0.3412f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0912f, -0.0822f, -0.0437f, 0.9915f), new Vector3(-0.055f, -0.3228f, 0.54f), new Quaternion(0.0317f, 0.1305f, -0.0042f, 0.9909f), new Vector3(-0.0f, -0.3178f, 0.55f), new Quaternion(0.0389f, 0.9011f, -0.0812f, 0.4242f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0884f, -0.0852f, -0.0104f, 0.9924f), new Vector3(-0.055f, -0.3372f, 0.54f), new Quaternion(0.025f, 0.1305f, -0.0034f, 0.9911f), new Vector3(-0.0f, -0.3322f, 0.55f), new Quaternion(-0.0081f, -0.9834f, 0.0218f, 0.1802f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0868f, -0.0868f, 0.0076f, 0.9924f), new Vector3(-0.055f, -0.345f, 0.54f), new Quaternion(0.0173f, 0.1305f, -0.0023f, 0.9913f), new Vector3(-0.0f, -0.34f, 0.55f), new Quaternion(0.0015f, -0.9984f, 0.0349f, 0.0436f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0868f, -0.0868f, 0.0076f, 0.9924f), new Vector3(-0.0522f, -0.3422f, 0.5369f), new Quaternion(0.0109f, 0.1305f, -0.0011f, 0.9914f), new Vector3(0.0028f, -0.3372f, 0.5469f), new Quaternion(0.0018f, -0.9986f, 0.0312f, 0.0436f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0868f, -0.0868f, 0.0076f, 0.9924f), new Vector3(-0.0451f, -0.3351f, 0.5294f), new Quaternion(0.0061f, 0.1305f, 0.0f, 0.9914f), new Vector3(0.0099f, -0.3301f, 0.5394f), new Quaternion(0.0012f, -0.9988f, 0.0226f, 0.0436f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0868f, -0.0868f, 0.0076f, 0.9924f), new Vector3(-0.0354f, -0.3254f, 0.5206f), new Quaternion(0.0028f, 0.1305f, 0.0007f, 0.9914f), new Vector3(0.0196f, -0.3204f, 0.5306f), new Quaternion(0.0003f, -0.999f, 0.0123f, 0.0436f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0868f, -0.0868f, 0.0076f, 0.9924f), new Vector3(-0.0248f, -0.3148f, 0.5131f), new Quaternion(0.0009f, 0.1305f, 0.0008f, 0.9914f), new Vector3(0.0302f, -0.3098f, 0.5231f), new Quaternion(-0.0003f, -0.999f, 0.0037f, 0.0436f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0868f, -0.0868f, 0.0076f, 0.9924f), new Vector3(-0.015f, -0.305f, 0.51f), new Quaternion(0.0f, 0.1305f, 0.0f, 0.9914f), new Vector3(0.04f, -0.3f, 0.52f), new Quaternion(0.0f, -0.999f, 0.0f, 0.0436f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0868f, -0.0868f, 0.0076f, 0.9924f), new Vector3(-0.0078f, -0.2978f, 0.51f), new Quaternion(-0.016f, 0.1295f, -0.1212f, 0.984f), new Vector3(0.0472f, -0.2928f, 0.52f), new Quaternion(0.122f, -0.9916f, -0.0053f, 0.0433f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0868f, -0.0868f, 0.0076f, 0.9924f), new Vector3(-0.005f, -0.295f, 0.51f), new Quaternion(-0.0316f, 0.1266f, -0.2399f, 0.962f), new Vector3(0.05f, -0.29f, 0.52f), new Quaternion(0.2417f, -0.9694f, -0.0106f, 0.0423f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0868f, -0.0868f, 0.0076f, 0.9924f), new Vector3(-0.005f, -0.298f, 0.51f), new Quaternion(-0.0125f, 0.1299f, -0.095f, 0.9869f), new Vector3(0.05f, -0.293f, 0.52f), new Quaternion(0.0958f, -0.9944f, -0.0042f, 0.0434f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0868f, -0.0868f, 0.0076f, 0.9924f), new Vector3(-0.005f, -0.305f, 0.51f), new Quaternion(0.0068f, 0.1303f, 0.0519f, 0.9901f), new Vector3(0.05f, -0.3f, 0.52f), new Quaternion(-0.0523f, -0.9977f, 0.0023f, 0.0436f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0868f, -0.0868f, 0.0076f, 0.9924f), new Vector3(0.0039f, -0.3138f, 0.5085f), new Quaternion(0.0063f, 0.1304f, 0.048f, 0.9903f), new Vector3(0.0589f, -0.3088f, 0.5185f), new Quaternion(-0.0484f, -0.9979f, 0.0021f, 0.0436f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0868f, -0.0868f, 0.0076f, 0.9924f), new Vector3(0.0261f, -0.3241f, 0.5048f), new Quaternion(0.0051f, 0.1304f, 0.0384f, 0.9907f), new Vector3(0.0811f, -0.3191f, 0.5148f), new Quaternion(-0.0387f, -0.9983f, 0.0017f, 0.0436f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0868f, -0.0868f, 0.0076f, 0.9924f), new Vector3(0.055f, -0.3362f, 0.5f), new Quaternion(0.0034f, 0.1305f, 0.0259f, 0.9911f), new Vector3(0.11f, -0.3312f, 0.51f), new Quaternion(-0.0261f, -0.9987f, 0.0011f, 0.0436f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0868f, -0.0868f, 0.0076f, 0.9924f), new Vector3(0.0839f, -0.3502f, 0.4952f), new Quaternion(0.0018f, 0.1305f, 0.0135f, 0.9914f), new Vector3(0.1389f, -0.3452f, 0.5052f), new Quaternion(-0.0136f, -0.999f, 0.0006f, 0.0436f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0868f, -0.0868f, 0.0076f, 0.9924f), new Vector3(0.1061f, -0.3664f, 0.4915f), new Quaternion(0.0005f, 0.1305f, 0.0038f, 0.9914f), new Vector3(0.1611f, -0.3614f, 0.5015f), new Quaternion(-0.0039f, -0.999f, 0.0002f, 0.0436f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0868f, -0.0868f, 0.0076f, 0.9924f), new Vector3(0.115f, -0.385f, 0.49f), new Quaternion(0.0f, 0.1305f, 0.0f, 0.9914f), new Vector3(0.17f, -0.38f, 0.5f), new Quaternion(0.0f, -0.999f, 0.0f, 0.0436f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0868f, -0.0868f, 0.0076f, 0.9924f), new Vector3(0.0869f, -0.4056f, 0.4947f), new Quaternion(0.0f, 0.1305f, 0.0f, 0.9914f), new Vector3(0.1419f, -0.4006f, 0.5047f), new Quaternion(0.0f, -0.9748f, 0.0f, 0.2233f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0868f, -0.0868f, 0.0076f, 0.9924f), new Vector3(0.025f, -0.4249f, 0.505f), new Quaternion(0.0f, 0.1305f, 0.0f, 0.9914f), new Vector3(0.08f, -0.4199f, 0.515f), new Quaternion(0.0f, -0.6915f, 0.0f, 0.7224f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0868f, -0.0868f, 0.0076f, 0.9924f), new Vector3(-0.0369f, -0.4394f, 0.5153f), new Quaternion(0.0f, 0.1305f, 0.0f, 0.9914f), new Vector3(0.0181f, -0.4344f, 0.5253f), new Quaternion(0.0f, -0.1805f, 0.0f, 0.9836f)),
            new Frame(new Vector3(0.045f, -0.135f, 0.54f), new Quaternion(0.0868f, -0.0868f, 0.0076f, 0.9924f), new Vector3(-0.065f, -0.445f, 0.52f), new Quaternion(0.0f, 0.1305f, 0.0f, 0.9914f), new Vector3(-0.01f, -0.44f, 0.53f), new Quaternion(0.0f, 0.0f, 0.0f, 1.0f)),
        };

        /// <summary>The pose <paramref name="t"/> seconds in (wraps), blended between frames.</summary>
        public static Frame Sample(float t)
        {
            float span = Frames.Length - 1;
            float f = Mathf.Repeat(t / Length, 1f) * span;
            int i = Mathf.Min(Mathf.FloorToInt(f), Frames.Length - 2);
            float k = f - i;
            var a = Frames[i];
            var b = Frames[i + 1];
            return new Frame(Vector3.Lerp(a.RightPos, b.RightPos, k), Quaternion.Slerp(a.RightRot, b.RightRot, k),
                Vector3.Lerp(a.LeftPos, b.LeftPos, k), Quaternion.Slerp(a.LeftRot, b.LeftRot, k),
                Vector3.Lerp(a.GlassPos, b.GlassPos, k), Quaternion.Slerp(a.GlassRot, b.GlassRot, k));
        }
    }
}
