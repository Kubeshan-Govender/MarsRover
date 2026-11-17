using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>Six-wheel, low-speed rover drive controller for the prototype.</summary>
[RequireComponent(typeof(Rigidbody))]
public sealed class RoverController : MonoBehaviour
{
    [Header("Wheel references")]
    [SerializeField] private WheelCollider[] wheels = new WheelCollider[6];
    [SerializeField] private Transform[] wheelMeshes = new Transform[6];
    [Header("Drive tuning")]
    [SerializeField, Min(0f)] private float motorTorque = 2200f;
    [SerializeField, Min(0f)] private float maximumSpeedKph = 12f;
    [SerializeField, Min(0f)] private float steeringAngle = 28f;
    [SerializeField, Range(0f, 1f)] private float rearSteeringRatio = 0.7f;
    [SerializeField, Min(0f)] private float pivotTurnSpeedLimitKph = 1.5f;
    [SerializeField, Min(0f)] private float pivotTurnTorque = 320f;
    [SerializeField, Min(0f)] private float brakingTorque = 1800f;
    [SerializeField, Min(0f)] private float coastBrakeTorque = 160f;
    [SerializeField, Range(0f, 1f)] private float impactSpeedRetention = 0.25f;
    [SerializeField, Min(0f)] private float impactBrakeDuration = 0.2f;
    [SerializeField, Min(0f)] private float impactSpeedThreshold = 1.8f;
    [SerializeField, Range(0.1f, 1f)] private float highSpeedSteeringScale = 0.48f;
    [SerializeField, Min(0f)] private float surfaceTransitionRate = 2f;
    [SerializeField, Min(0f)] private float safePositionUpdateInterval = 1f;
    [SerializeField, Min(0f)] private float recoveryCooldown = 2f;
    [Header("Chassis")]
    [SerializeField] private Vector3 centerOfMassOffset = new Vector3(0f, -0.52f, 0f);

    private Rigidbody body;
    private WheelFrictionCurve[] baseForwardFriction;
    private WheelFrictionCurve[] baseSidewaysFriction;
    private float[] currentForwardGrip;
    private float[] currentSidewaysGrip;
    private float driveInput;
    private float steerInput;
    private bool brakeInput;
    private bool wasdInputReceived;
    private bool recoveryRequested;
    private bool recoveryInputLock;
    private ParticleSystem sandDust;
    private Vector3 safePosition;
    private Quaternion safeRotation;
    private float nextSafePositionTime;
    private float lastRecoveryTime = -10f;
    private float recoveryMessageUntil;
    private float impactBrakeUntil;
    private int sandContactCount;
    private RoverSurfaceType currentSurface = RoverSurfaceType.HardPackedSoil;

    public float SpeedKph => body == null ? 0f : body.linearVelocity.magnitude * 3.6f;
    public string CurrentSurfaceName => RoverSurface.DisplayName(currentSurface);

    public void StopForMissionCompletion()
    {
        driveInput = steerInput = 0f;
        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
        foreach (WheelCollider wheel in wheels)
        {
            if (wheel == null) continue;
            wheel.motorTorque = 0f;
            wheel.brakeTorque = brakingTorque;
        }
        enabled = false;
    }

    private void Awake()
    {
        Time.timeScale = 1f;
        body = GetComponent<Rigidbody>();
        body.centerOfMass = centerOfMassOffset;
        EnsureFrictionCache();
        CreateDustEffect();
        safePosition = body.position;
        safeRotation = UprightRotation(body.rotation);
    }

    private void EnsureFrictionCache()
    {
        if (wheels == null) return;
        if (baseForwardFriction != null && baseForwardFriction.Length == wheels.Length &&
            baseSidewaysFriction != null && baseSidewaysFriction.Length == wheels.Length &&
            currentForwardGrip != null && currentForwardGrip.Length == wheels.Length &&
            currentSidewaysGrip != null && currentSidewaysGrip.Length == wheels.Length) return;

        baseForwardFriction = new WheelFrictionCurve[wheels.Length];
        baseSidewaysFriction = new WheelFrictionCurve[wheels.Length];
        currentForwardGrip = new float[wheels.Length];
        currentSidewaysGrip = new float[wheels.Length];
        for (int i = 0; i < wheels.Length; i++)
        {
            if (wheels[i] == null) continue;
            baseForwardFriction[i] = wheels[i].forwardFriction;
            baseSidewaysFriction[i] = wheels[i].sidewaysFriction;
            currentForwardGrip[i] = 1f;
            currentSidewaysGrip[i] = 1f;
        }
    }

    private void EnsureRuntimeReferences()
    {
        if (body == null)
        {
            body = GetComponent<Rigidbody>();
            if (body != null) body.centerOfMass = centerOfMassOffset;
        }
        EnsureFrictionCache();
        if (sandDust == null) CreateDustEffect();
    }

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null) { driveInput = steerInput = 0f; brakeInput = false; wasdInputReceived = false; return; }
        if (Time.timeScale == 0f)
        {
            driveInput = steerInput = 0f;
            brakeInput = false;
            wasdInputReceived = false;
            return;
        }
        driveInput = (keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f);
        steerInput = (keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f);
        if (recoveryInputLock)
        {
            bool anyDriveKeyHeld = keyboard.wKey.isPressed || keyboard.sKey.isPressed || keyboard.aKey.isPressed || keyboard.dKey.isPressed;
            if (!anyDriveKeyHeld) recoveryInputLock = false;
            else driveInput = steerInput = 0f;
        }
        brakeInput = keyboard.spaceKey.isPressed;
        recoveryRequested |= keyboard.rKey.wasPressedThisFrame;
        wasdInputReceived = driveInput != 0f || steerInput != 0f;
    }

    private void FixedUpdate()
    {
        if (wheels == null || wheels.Length != 6) return;
        EnsureRuntimeReferences();
        if (body == null) return;
        UpdateSurfaceTraction();
        UpdateSafePosition();
        if (recoveryRequested)
        {
            recoveryRequested = false;
            if (TryRecover()) return;
        }
        float speedFactor = Mathf.Clamp01(SpeedKph / maximumSpeedKph);
        float appliedSteer = steerInput * steeringAngle * Mathf.Lerp(1f, highSpeedSteeringScale, speedFactor);
        float signedForwardSpeed = Vector3.Dot(body.linearVelocity, transform.forward) * 3.6f;
        bool pivotTurning = Mathf.Abs(driveInput) < 0.01f && Mathf.Abs(steerInput) > 0.01f &&
                            SpeedKph <= pivotTurnSpeedLimitKph && !brakeInput && Time.time >= impactBrakeUntil;

        for (int i = 0; i < wheels.Length; i++)
        {
            WheelCollider wheel = wheels[i];
            if (wheel == null) continue;

            if (pivotTurning)
            {
                // Point each wheel along the tangent of a circle around the chassis center.
                // This lets the rover rotate in place using its six driven wheels.
                wheel.steerAngle = GetPivotSteeringAngle(wheel, out float wheelDriveDirection);
                wheel.brakeTorque = 0f;
                wheel.motorTorque = steerInput * pivotTurnTorque * wheelDriveDirection;
                continue;
            }

            if (i == 0 || i == 1)
                wheel.steerAngle = appliedSteer;
            else if (i == 4 || i == 5)
                wheel.steerAngle = -appliedSteer * rearSteeringRatio;
            else
                wheel.steerAngle = 0f;

            if (Time.time < impactBrakeUntil)
            {
                wheel.motorTorque = 0f;
                wheel.brakeTorque = brakingTorque;
                continue;
            }

            // Opposite input first brakes; reverse torque is allowed once nearly stopped.
            float requestedDirection = driveInput;
            bool changingDirection = Mathf.Abs(signedForwardSpeed) > 1.2f &&
                                     Mathf.Sign(signedForwardSpeed) != Mathf.Sign(requestedDirection) && requestedDirection != 0f;
            float inputSpeed = signedForwardSpeed * Mathf.Sign(requestedDirection);
            float speedTorqueScale = requestedDirection == 0f
                ? 0f
                : Mathf.Clamp01((maximumSpeedKph - Mathf.Max(0f, inputSpeed)) / 0.8f);
            float overspeedBrake = Mathf.Clamp((Mathf.Abs(signedForwardSpeed) - maximumSpeedKph) * 200f, 0f, 250f);
            float automaticBrake = Mathf.Max(overspeedBrake, Mathf.Abs(requestedDirection) < 0.01f ? coastBrakeTorque : 0f);
            wheel.brakeTorque = brakeInput || changingDirection ? brakingTorque : automaticBrake;
            wheel.motorTorque = changingDirection || brakeInput ? 0f : requestedDirection * motorTorque * speedTorqueScale;
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        Vector3 relativeVelocity = collision.relativeVelocity;
        if (relativeVelocity.magnitude < impactSpeedThreshold) return;

        float greatestApproachSpeed = 0f;
        Vector3 impactNormal = Vector3.zero;
        for (int i = 0; i < collision.contactCount; i++)
        {
            Vector3 normal = collision.GetContact(i).normal;
            normal.y = 0f;
            if (normal.sqrMagnitude < 0.1f) continue;
            normal.Normalize();
            float approachSpeed = -Vector3.Dot(relativeVelocity, normal);
            if (approachSpeed > greatestApproachSpeed)
            {
                greatestApproachSpeed = approachSpeed;
                impactNormal = normal;
            }
        }

        if (greatestApproachSpeed < impactSpeedThreshold) return;
        Vector3 velocity = body.linearVelocity;
        float inwardSpeed = Vector3.Dot(velocity, impactNormal);
        if (inwardSpeed < 0f)
            velocity -= impactNormal * inwardSpeed * (1f - impactSpeedRetention);
        if (velocity.y > 0f) velocity.y *= impactSpeedRetention;
        body.linearVelocity = velocity;
        impactBrakeUntil = Time.time + impactBrakeDuration;
    }

    private void UpdateSurfaceTraction()
    {
        int hardSoilCount = 0;
        int rockCount = 0;
        int sandCount = 0;
        sandContactCount = 0;
        Vector3 dustPosition = Vector3.zero;
        float blendStep = surfaceTransitionRate * Time.fixedDeltaTime;

        for (int i = 0; i < wheels.Length; i++)
        {
            WheelCollider wheel = wheels[i];
            if (wheel == null) continue;

            bool grounded = wheel.GetGroundHit(out WheelHit hit);
            RoverSurface surface = grounded
                ? hit.collider.GetComponentInParent<RoverSurface>()
                : null;
            float targetForward = surface == null ? 1f : surface.ForwardGrip;
            float targetSideways = surface == null ? 1f : surface.SidewaysGrip;
            RoverSurfaceType surfaceType = surface == null ? RoverSurfaceType.HardPackedSoil : surface.SurfaceType;
            if (grounded)
            {
                switch (surfaceType)
                {
                    case RoverSurfaceType.Rock: rockCount++; break;
                    case RoverSurfaceType.Sand: sandCount++; break;
                    default: hardSoilCount++; break;
                }
                if (surfaceType == RoverSurfaceType.Sand)
                {
                    sandContactCount++;
                    dustPosition += hit.point;
                }
            }

            currentForwardGrip[i] = Mathf.MoveTowards(currentForwardGrip[i], targetForward, blendStep);
            currentSidewaysGrip[i] = Mathf.MoveTowards(currentSidewaysGrip[i], targetSideways, blendStep);
            WheelFrictionCurve forward = baseForwardFriction[i];
            forward.stiffness *= currentForwardGrip[i];
            WheelFrictionCurve sideways = baseSidewaysFriction[i];
            sideways.stiffness *= currentSidewaysGrip[i];
            wheel.forwardFriction = forward;
            wheel.sidewaysFriction = sideways;
        }

        if (rockCount > hardSoilCount && rockCount >= sandCount) currentSurface = RoverSurfaceType.Rock;
        else if (sandCount > hardSoilCount && sandCount > rockCount) currentSurface = RoverSurfaceType.Sand;
        else currentSurface = RoverSurfaceType.HardPackedSoil;

        float activity = Mathf.Max(Mathf.Abs(driveInput), Mathf.Abs(steerInput) * 0.5f);
        float dustRate = sandContactCount > 0 ? activity * 14f : 0f;
        var emission = sandDust.emission;
        emission.rateOverTime = dustRate;
        emission.enabled = dustRate > 0.1f;
        if (sandContactCount > 0) sandDust.transform.position = dustPosition / sandContactCount + Vector3.up * 0.08f;
    }

    private void CreateDustEffect()
    {
        if (sandDust != null) return;
        sandDust = GetComponentInChildren<ParticleSystem>();
        if (sandDust != null) return;
        GameObject dustObject = new GameObject("Sand Dust");
        dustObject.transform.SetParent(transform, false);
        sandDust = dustObject.AddComponent<ParticleSystem>();
        var main = sandDust.main;
        main.loop = true;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = 0.65f;
        main.startSpeed = 0.45f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.24f);
        main.startColor = new Color(0.72f, 0.36f, 0.19f, 0.55f);
        main.gravityModifier = 0.12f;
        var emission = sandDust.emission;
        emission.enabled = false;
        emission.rateOverTime = 0f;
        var shape = sandDust.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = 0.35f;
        var renderer = dustObject.GetComponent<ParticleSystemRenderer>();
        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader != null) renderer.material = new Material(shader);
        sandDust.Play();
    }

    private void UpdateSafePosition()
    {
        if (Time.time < nextSafePositionTime) return;
        nextSafePositionTime = Time.time + safePositionUpdateInterval;
        if (Vector3.Dot(transform.up, Vector3.up) < 0.72f || SpeedKph > 12f) return;

        int groundedWheels = 0;
        for (int i = 0; i < wheels.Length; i++)
            if (wheels[i] != null && wheels[i].isGrounded) groundedWheels++;
        if (groundedWheels < 4) return;

        safePosition = body.position;
        safeRotation = UprightRotation(body.rotation);
    }

    private bool TryRecover()
    {
        if (Time.time - lastRecoveryTime < recoveryCooldown) return false;
        lastRecoveryTime = Time.time;
        recoveryInputLock = true;
        body.position = safePosition + Vector3.up * 0.55f;
        body.rotation = safeRotation;
        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
        foreach (WheelCollider wheel in wheels)
        {
            if (wheel == null) continue;
            wheel.motorTorque = 0f;
            wheel.brakeTorque = brakingTorque;
        }
        Physics.SyncTransforms();
        recoveryMessageUntil = Time.time + 2f;
        return true;
    }

    private static Quaternion UprightRotation(Quaternion rotation) => Quaternion.Euler(0f, rotation.eulerAngles.y, 0f);

    private static float GetPivotSteeringAngle(WheelCollider wheel, out float wheelDriveDirection)
    {
        Vector3 position = wheel.transform.localPosition;
        float angle = Mathf.Atan2(position.z, -position.x) * Mathf.Rad2Deg;
        wheelDriveDirection = 1f;
        // A wheel rolls the same along either direction of its axle, so keep the steering
        // angle within +/- 90 degrees to avoid flipping the wheel through a full half-turn.
        if (angle > 90f) { angle -= 180f; wheelDriveDirection = -1f; }
        if (angle < -90f) { angle += 180f; wheelDriveDirection = -1f; }
        return angle;
    }

    private void LateUpdate()
    {
        if (wheels == null || wheelMeshes == null) return;
        int count = Mathf.Min(wheels.Length, wheelMeshes.Length);
        for (int i = 0; i < count; i++)
            if (wheels[i] != null && wheelMeshes[i] != null)
            {
                wheels[i].GetWorldPose(out Vector3 position, out Quaternion rotation);
                wheelMeshes[i].SetPositionAndRotation(position, rotation);
            }
    }

    private void OnGUI()
    {
        if (Time.timeScale == 0f) return;
        GUI.color = Color.white;
        GUI.Label(new Rect(16f, 16f, 390f, 26f),
            wasdInputReceived ? "W/S Drive  ·  A/D Steer  ·  Space Brake  ·  E Interact" : "Click the Game view, then W/S Drive · A/D Steer · Space Brake · E Interact");
        GUI.Label(new Rect(16f, 42f, 520f, 24f), $"R: Recover   C: View   Esc: Pause");
        if (Time.time < recoveryMessageUntil) GUI.Label(new Rect(16f, 66f, 260f, 24f), "Rover recovered to a safe position");
    }

    private void OnDisable()
    {
        if (Time.timeScale == 0f) Time.timeScale = 1f;
    }

    private void OnValidate()
    {
        maximumSpeedKph = Mathf.Max(0.1f, maximumSpeedKph);
        motorTorque = Mathf.Max(0f, motorTorque);
        brakingTorque = Mathf.Max(0f, brakingTorque);
    }
}
