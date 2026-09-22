using UnityEngine;

// 半俯视跟随相机。Q/E 旋转（松手吸附 90° 整数倍），滚轮缩放，
// Tab 切换透视/正交 —— 用"长焦逼近"做平滑过渡：
//   透视投影在 FOV→0、距离→∞ 且可视高度不变时收敛到正交，
//   所以切正交时把 FOV 从 fov 缩到 orthoSwitchFov、同时后退保持可视高度，
//   到位后再切成真·正交（此时肉眼已看不出差别，切换不可见）。
// 全程以"可视高度 viewH"为真值。

namespace Sokoban3D.Framework
{
    public class CameraController : MonoBehaviour
    {
        public Transform target;
        public float pitch = 70f;
        public float yaw = 0f;
        public float distance = 8f;
        public float minDistance = 4f;
        public float maxDistance = 20f;
        public float rotateSpeed = 120f;
        public float snapTime = 0.12f;

        [Header("投影")]
        public bool orthographic = false;          // 目标投影（过渡开始时立即翻转，供 UI 反映）
        public float orthographicSize = 6f;        // 正交半高
        public float fieldOfView = 60f;            // 透视 FOV
        public float orthoSwitchFov = 6f;          // 收敛到正交时的最小 FOV
        public float projectionSwitchTime = 0.35f; // 过渡时长（秒）

        public float followSmooth = 0f;

        public bool IsRotating { get; private set; }
        public bool IsProjectionSwitching { get { return _switching; } }

        Camera _cam;
        Camera Cam { get { if (_cam == null) _cam = GetComponent<Camera>(); return _cam; } }

        bool _switching;
        float _switchT;
        bool _switchToOrtho;
        float _viewH;                  // 过渡期间恒定的可视高度
        float _transitionDistance;     // 过渡期间的相机距离
        float _savedNear = -1f, _savedFar = -1f;

        Vector3 _pivot;
        bool _hasPivot;
        float _targetYaw;
        float _yawVelocity;
        bool _snapping;

        float _initYaw;
        float _initDistance;
        float _initOrthoSize;

        static float FovK(float fov) { return Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad); }

        void Awake()
        {
            _initYaw = yaw;
            _initDistance = distance;

            // 正交的"默认尺寸"：
            //   一开始就是正交 → 用它自己的初值；
            //   一开始是透视 → 用与透视默认等价的尺寸（distance × tan(FOV/2)），
            //     这样"透视默认 → Tab 切正交"之后按重置视角不会跳变。
            _initOrthoSize = orthographic
                ? orthographicSize
                : distance * Mathf.Max(0.0001f, FovK(fieldOfView));
        }

        // 重置旋转 + 缩放到最初值（不动透视/正交）
        public void ResetView()
        {
            yaw = _initYaw;
            _targetYaw = _initYaw;
            _yawVelocity = 0f;
            _snapping = false;
            IsRotating = false;

            distance = _initDistance;
            orthographicSize = _initOrthoSize;
        }

        // 顺时针 / 逆时针转 90°（+1 / -1）。复用"松手吸附"那套平滑，连点会叠加到下一次的 90°。
        public void RotateStep(int dir)
        {
            float baseYaw = IsRotating ? _targetYaw : Mathf.Round(yaw / 90f) * 90f;
            _targetYaw = baseYaw + dir * 90f;
            _snapping = true;
            IsRotating = true;
            _yawVelocity = 0f;
        }

        public void ToggleProjection()
        {
            if (_switching || Cam == null) return;

            _viewH = orthographic
                ? orthographicSize * 2f
                : distance * 2f * FovK(fieldOfView);

            _switchToOrtho = !orthographic;
            orthographic = _switchToOrtho;   // 逻辑目标立刻切换
            _switching = true;
            _switchT = 0f;
        }

        void LateUpdate()
        {
            // ---- 旋转 ----
            float rot = 0f;
            if (Input.GetKey(KeyCode.Q)) rot += 1f;
            if (Input.GetKey(KeyCode.E)) rot -= 1f;

            if (rot != 0f)
            {
                yaw += rot * rotateSpeed * Time.deltaTime;
                IsRotating = true;
                _snapping = false;
                _yawVelocity = 0f;
            }
            else if (IsRotating)
            {
                if (!_snapping)
                {
                    _targetYaw = Mathf.Round(yaw / 90f) * 90f;
                    _snapping = true;
                }

                yaw = Mathf.SmoothDampAngle(yaw, _targetYaw, ref _yawVelocity, snapTime);

                if (Mathf.Abs(Mathf.DeltaAngle(yaw, _targetYaw)) < 0.05f)
                {
                    yaw = _targetYaw;
                    _yawVelocity = 0f;
                    IsRotating = false;
                    _snapping = false;
                }
            }

            var cam = Cam;
            if (cam != null && _savedNear < 0f)
            {
                _savedNear = cam.nearClipPlane;
                _savedFar = cam.farClipPlane;
            }

            // ---- 缩放（过渡期间禁用，避免与过渡抢参数）----
            if (!_switching)
            {
                float scroll = Input.GetAxis("Mouse ScrollWheel");
                if (Mathf.Abs(scroll) > 0.0001f)
                {
                    float k = Mathf.Max(0.0001f, FovK(fieldOfView));
                    if (orthographic)
                        orthographicSize = Mathf.Clamp(orthographicSize - scroll * 5f * k, minDistance * k, maxDistance * k);
                    else
                        distance = Mathf.Clamp(distance - scroll * 5f, minDistance, maxDistance);
                }
            }

            UpdateProjection();

            // ---- 跟随 ----
            if (target != null)
            {
                if (!_hasPivot)
                {
                    _pivot = target.position;
                    _hasPivot = true;
                }

                _pivot = followSmooth > 0f
                    ? Vector3.Lerp(_pivot, target.position, 1f - Mathf.Exp(-Time.deltaTime / followSmooth))
                    : target.position;
            }

            if (!_hasPivot) return;

            float dist = _switching ? _transitionDistance : distance;
            Quaternion look = Quaternion.Euler(pitch, yaw, 0f);
            transform.position = _pivot - (look * Vector3.forward) * dist;
            transform.rotation = look;
        }

        void UpdateProjection()
        {
            var cam = Cam;
            if (cam == null) return;

            if (_switching)
            {
                _switchT += Time.deltaTime / Mathf.Max(0.01f, projectionSwitchTime);
                float t = Mathf.Clamp01(_switchT);
                float e = Mathf.SmoothStep(0f, 1f, t);

                float fov = _switchToOrtho
                    ? Mathf.Lerp(fieldOfView, orthoSwitchFov, e)
                    : Mathf.Lerp(orthoSwitchFov, fieldOfView, e);

                cam.orthographic = false;
                cam.fieldOfView = fov;

                _transitionDistance = _viewH / Mathf.Max(0.0001f, 2f * FovK(fov));

                // 相机退得很远，近/远裁剪面按距离收紧，避免精度问题
                cam.nearClipPlane = Mathf.Max(0.1f, _transitionDistance - _viewH * 3f);
                cam.farClipPlane = _transitionDistance + _viewH * 6f + 50f;

                if (t >= 1f)
                {
                    _switching = false;
                    if (_switchToOrtho)
                    {
                        orthographicSize = _viewH * 0.5f;
                        cam.orthographic = true;
                        cam.orthographicSize = orthographicSize;
                    }
                    else
                    {
                        cam.orthographic = false;
                    }

                    cam.fieldOfView = fieldOfView;
                    distance = _viewH / Mathf.Max(0.0001f, 2f * FovK(fieldOfView));
                    cam.nearClipPlane = _savedNear;
                    cam.farClipPlane = _savedFar;
                }
                return;
            }

            // ---- 稳态 ----
            cam.orthographic = orthographic;
            cam.fieldOfView = fieldOfView;
            if (orthographic)
            {
                float k = Mathf.Max(0.0001f, FovK(fieldOfView));
                orthographicSize = Mathf.Clamp(orthographicSize, minDistance * k, maxDistance * k);
                cam.orthographicSize = orthographicSize;
            }
        }
    }
}
