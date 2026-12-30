using System;
using EFT;
using EFT.CameraControl;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace BtrDrivable
{
    public class BtrChaseCameraState : CameraState
    {
        public BtrChaseCameraState(IntPtr pointer) : base(pointer)
        {
        }

        public static BtrChaseCameraState Create(PlayerCameraController playerCameraController)
        {
            if (!ClassInjector.IsTypeRegisteredInIl2Cpp<BtrChaseCameraState>())
                ClassInjector.RegisterTypeInIl2Cpp<BtrChaseCameraState>();
            var pointer = ClassInjector.DerivedConstructorPointer<BtrChaseCameraState>();
            var state = new BtrChaseCameraState(pointer);
            ClassInjector.DerivedConstructorBody(state);
            ClassInjector.InvokeBaseConstructor<CameraState>(state, playerCameraController);
            return state;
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