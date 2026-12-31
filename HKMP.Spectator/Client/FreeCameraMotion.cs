using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal static class FreeCameraMotion
    {
        internal static Vector3 Advance(Vector3 current, Vector3 target, ref Vector3 velocity,
            float smoothTime, float dt)
        {
            if (dt <= 0f) return current;
            float dx = current.x - target.x;
            float dy = current.y - target.y;
            if (dx * dx + dy * dy < 0.000001f && velocity.sqrMagnitude < 0.0001f)
            {
                velocity = Vector3.zero;
                return new Vector3(target.x, target.y, current.z);
            }

            float omega = 2f / smoothTime;
            float k = omega * dt;
            float decay = 1f / (1f + k + k * k * (0.48f + 0.235f * k));
            float tx = (velocity.x + omega * dx) * dt;
            float ty = (velocity.y + omega * dy) * dt;
            float x = (dx + tx) * decay;
            float y = (dy + ty) * decay;
            if (x * dx + y * dy < 0f)
            {
                velocity = Vector3.zero;
                return new Vector3(target.x, target.y, current.z);
            }

            velocity.x = (velocity.x - omega * tx) * decay;
            velocity.y = (velocity.y - omega * ty) * decay;
            return new Vector3(target.x + x, target.y + y, current.z);
        }
    }
}
