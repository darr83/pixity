using Godot;

namespace MillbrookGame.Render;

/// <summary>
/// Orthographic isometric camera. Rotates in 90° steps, zooms in fixed steps and snaps
/// to whole low-res pixels so the pixel art never shimmers.
/// </summary>
public partial class IsoCamera : Node3D
{
    public Camera3D Cam;
    public Vector3 Target = new(1300, 6, 1300);
    public int Yaw;                       // 0..3
    public int ZoomIndex = 3;
    public static readonly float[] Zooms = { 60, 100, 160, 260, 420, 680, 1000 };
    public int LowResHeight = 450;
    public float Pitch = 30f;
    float _yawAnim;                       // smooth rotation, degrees
    public float PanSpeed = 1.0f;

    public float OrthoSize => Zooms[ZoomIndex];

    public override void _Ready()
    {
        Cam = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Near = 1, Far = 6000, Current = true };
        AddChild(Cam);
        _yawAnim = YawDegrees;
        Apply();
    }

    float YawDegrees => 45 + 90 * Yaw;

    public void Rotate(int dir) { Yaw = (Yaw + dir + 4) % 4; }
    public void Zoom(int dir) { ZoomIndex = Mathf.Clamp(ZoomIndex + dir, 0, Zooms.Length - 1); }

    /// <summary>Ground-plane directions for panning relative to the current view.</summary>
    public Vector3 ScreenRight => new Vector3(Mathf.Cos(Mathf.DegToRad(_yawAnim)), 0, -Mathf.Sin(Mathf.DegToRad(_yawAnim)));
    public Vector3 ScreenUp => new Vector3(-Mathf.Sin(Mathf.DegToRad(_yawAnim)), 0, -Mathf.Cos(Mathf.DegToRad(_yawAnim)));

    public void Pan(Vector2 screenDelta)
    {
        // screen pixels (low-res) to world metres
        float ps = OrthoSize / LowResHeight;
        Target += ScreenRight * (-screenDelta.X * ps) + ScreenUp * (screenDelta.Y * ps / Mathf.Sin(Mathf.DegToRad(Pitch)));
    }

    public override void _Process(double delta)
    {
        float goal = YawDegrees;
        float diff = Mathf.Wrap(goal - _yawAnim, -180, 180);
        _yawAnim = Mathf.Abs(diff) < 0.5f ? goal : _yawAnim + diff * Mathf.Min(1, (float)delta * 12);
        Apply();
    }

    public void Apply()
    {
        Cam.Size = OrthoSize;
        var basis = Basis.FromEuler(new Vector3(Mathf.DegToRad(-Pitch), Mathf.DegToRad(_yawAnim), 0));
        var pos = Target + basis.Z * 1500;
        // pixel snap in camera space
        float ps = OrthoSize / LowResHeight;
        var local = basis.Inverse() * pos;
        local.X = Mathf.Round(local.X / ps) * ps;
        local.Y = Mathf.Round(local.Y / ps) * ps;
        Cam.GlobalTransform = new Transform3D(basis, basis * local);
    }
}
