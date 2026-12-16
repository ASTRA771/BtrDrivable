using EFT;
using EFT.CameraControl;
using UnityEngine;

namespace BtrDrivable
{
    public class BtrChaseCameraState : CameraState
    {
        public BtrChaseCameraState(PlayerCameraController playerCameraController) : base(playerCameraController)
        {
        }

        public override void ManualFixedUpdate(float deltaTime)
        {
        }

        public override void ManualLateUpdate(float deltaTime)
        {
            Camera cam = null;
            try { cam = PlayerCameraController != null ? PlayerCameraController.Camera : null; } catch { }
            if (cam == null) cam = _camera;
            if (cam == null) return;

            var mgr = BtrDrivableManager.Active;
            var vehicle = mgr != null ? mgr.Vehicle : null;

            if (vehicle == null || !vehicle.IsOccupied)
            {
                var cp = _player != null ? _player.CameraPosition : null;
                if (cp != null) cam.transform.SetPositionAndRotation(cp.position, cp.rotation);
                return;
            }

            vehicle.UpdateChaseCamera(cam.transform, deltaTime);
        }

        public override void SetPointOfView(EPointOfView pointOfView)
        {
            if (pointOfView == EPointOfView.FirstPerson && PlayerCameraController != null)
                PlayerCameraController.InitiateOperation<FirstPersonCameraState>();
        }
    }
}
