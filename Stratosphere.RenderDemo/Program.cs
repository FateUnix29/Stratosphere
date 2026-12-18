using System.Diagnostics;
using System.Numerics;
using Stratosphere.Core.ECS;
using Stratosphere.Core.ECS.Components;
using Stratosphere.Core.ECS.Prototypes;
using Stratosphere.Core.Logging;
using Stratosphere.Core.Maths;
using Stratosphere.Images;
using Stratosphere.Rendering;
using Stratosphere.Rendering.Components;
using Stratosphere.Rendering.OpenGL;
using Stratosphere.Rendering.Systems;
using Stratosphere.Rendering.Text;
using Stratosphere.Physics;
using Stratosphere.Physics.Components;
using Stratosphere.Core.ECS.Systems;
using Stratosphere.Physics.Systems;

const float Zoom = 12f;
const float ArtPixelsPerUnit = 32f;
const bool DoPhysics = true;
const bool Ad = false;
const bool ResomiTextPrint = true;
string assets = Path.Combine(AppContext.BaseDirectory, "Assets");

using var logs = new LogManager { DefaultLevel = LogLevel.Debug };
logs.AddSink(new ConsoleSink());
logs.HookUnhandledExceptions();
var log = logs.GetSawmill("demo");

/* bullshit some font stuff in. */
string fontPath;
try { fontPath = args.Length > 0 ? args[0] : SystemFonts.Require(SystemFonts.CommonSans); }
catch (FileNotFoundException e) { log.Error(e.Message); return 1; }
log.Info($"Using font {fontPath}");
if (OperatingSystem.IsWindows()) log.Fatal("microsoft detected. there's an 11/10 chance the next call is going to fail.");
using var ttf = TtfFont.FromFile(fontPath);

GLBackend? backend = null;
var device = new RenderThread(
    () => backend = new GLBackend(new GLBackendSettings { Title = "Stratosphere Rendering Demo" }, logs.GetSawmill("gl")),
    log: logs.GetSawmill("render")
);

var textures = new TextureLibrary(device);
textures.Load("resomi", Path.Combine(assets, "Resomi.png"));
textures.Load("tandenian", Path.Combine(assets, "Tandenian_x4.png"));
//textures.Load("title", Path.Combine(assets, "title.png"));
textures.Load("heart", Path.Combine(assets, "yellow-heart.png"));
//textures.Load("bottom", Path.Combine(assets, "bottom.png"));

var fonts = new FontLibrary();
fonts.Add("32px", BakedFont.Bake(textures, "font-32px", ttf, 32f));
fonts.Add("96px", BakedFont.Bake(textures, "font-96px", ttf, 96f));

var prototypes = new PrototypeManager();
prototypes.ComponentFactory.RegisterAssembly(typeof(SpriteComponent).Assembly);
prototypes.LoadDirectory(assets);
prototypes.Resolve();

var world = new World(prototypes, logs);
world.AddSystemsFromAssembly(typeof(RenderSystem).Assembly);
world.AddSystemsFromAssembly(typeof(PhysicsSystem).Assembly);
world.InitializeSystems();

var renderer = world.GetSystem<RenderSystem>();
renderer.Device = device;
renderer.Textures = textures;
renderer.Fonts = fonts;

var resomi = world.Spawn("resomi");
var tandenian = world.Spawn("tandenian");
var title = world.Spawn(/*"title"*/ "empty");
var heart = world.Spawn("heart");
var bottom = world.Spawn(/*"bottom"*/ "empty");
var resT = world.Get<TransformComponent>(resomi);
resT.LocalPosition = new Vector3d(-0.6, 0.1, 0);
world.Get<TransformComponent>(tandenian).LocalPosition = new Vector3d(0.6, 0, 0);
world.Get<TransformComponent>(title).LocalPosition = new Vector3d(0, 0.55, 0);
world.Get<TransformComponent>(heart).LocalPosition = new Vector3d(0, 0, 0);
world.Get<TransformComponent>(bottom).LocalPosition = new Vector3d(0, -0.5, 0);

var titleComponent = world.Add<TextComponent>(title);
var bottomComponent = world.Add<TextComponent>(bottom);
titleComponent.Text = "Stratosphere"; titleComponent.Font = "96px"; titleComponent.PixelsPerUnit = 96f; titleComponent.Color = Color.White; titleComponent.Scale = new Vector2(0.25f, 0.25f);
bottomComponent.Text = $"Heavily inspired by RobustToolbox from Space Station 14{(Ad ? " - https://github.com/FateUnix29/Stratosphere" : "")}";
bottomComponent.Font = "32px"; bottomComponent.PixelsPerUnit = 96f; bottomComponent.Color = Color.White; bottomComponent.Scale = new Vector2(0.17f, 0.17f);

var eye = world.Spawn("eye");
world.Get<TransformComponent>(eye).LocalPosition = new Vector3d(0, 0, 1); /* no difference between 1 unit and 10 units due to orthographic */
var camera = world.Get<CameraComponent>(eye);
camera.ClearColor = Color.Black; /* so you can change it from black */

log.Info($"Showing at {Zoom} zoom! Close the window to quit.");

var clock = Stopwatch.StartNew();
double last = clock.Elapsed.TotalSeconds;
double nextStatus = double.MaxValue;

var resText = world.CreateBasic();

if (ResomiTextPrint)
    world.Add(resText, new TextComponent { Text = $"{resT.LocalPosition} : {resT.Cell}", Font = "32px", PixelsPerUnit = 96f, Color = Color.White, Scale = new Vector2(0.17f, 0.17f) });

if (DoPhysics)
{
    var gravityVolume = world.CreateBasic();
    world.Add(gravityVolume, new GravityVolumeComponent
    {
        Shape = GravityShape.Box,
        HalfExtents = new Vector3(100f,100f,100f),
        Direction = new Vector3(0,-1f,0),
        Strength = 4f
    });

    var floor = world.CreateBasic();
    world.Get<TransformComponent>(floor).LocalPosition = new Vector3d(0,-1,0);
    world.Add(floor, new PhysicsBodyComponent
    {
        Kind = BodyKind.Static,
        Shapes = { new PhysicsShapeData { Kind = PhysicsShapeKind.Box, HalfExtents = new Vector3(1f, 0.25f, 0.001f) } }
    });

    var floorSprite = world.Spawn("tandenian"); /* IF IT WORKS IT WORKS OK */
    var transforms = world.GetSystem<TransformSystem>();
    transforms.SetParent(floorSprite, floor, keepWorldPose: false);
    world.Get<TransformComponent>(floorSprite).LocalPosition = new Vector3d(0, 0, 0);
    world.Get<TransformComponent>(floorSprite).LocalRotation = Quaternion.CreateFromYawPitchRoll(float.DegreesToRadians(0), float.DegreesToRadians(0), float.DegreesToRadians(90));
    world.Get<SpriteComponent>(floorSprite).Scale = new Vector2(1, 5);

    world.Add(resomi, new PhysicsBodyComponent
    {
        Kind = BodyKind.Dynamic,
        Shapes = { new PhysicsShapeData { Kind = PhysicsShapeKind.Box, HalfExtents = new Vector3(1f, 0.5f, 0.1f), Density = 1f, Friction = 1f } },
        //LinearDamping = 0.1f,
        //AngularDamping =0.1f
    });
    resT.LocalPosition = new Vector3d(-0.6, 0, 0);
    resT.LocalRotation = Quaternion.Identity;

    const float RIDE_START = 2.5f;
    const float RIDE_DURATION = 5f / 60f;
    const float GRAV_2_START = 3.5f;

    float simulated = 0f;
    bool said = false;
    bool said2 = false;
    var physics = world.GetSystem<PhysicsSystem>();

    physics.BeforeStep += dt =>
    {
        simulated += dt;
        if (simulated < RIDE_START || simulated >= RIDE_START + RIDE_DURATION) return;
        if (!said) { log.Warning("Resomi is going for a wild ride."); said = true; }
        var force = new Vector3(5f, 5f, -15f);
        var offset = new Vector3(0.25f,0.25f,0.25f);
        //physics.ApplyForceAt(resomi, force, transforms.GetExactPose(resomi).Position + offset);
    };

    physics.BeforeStep += dt =>
    {
        if (simulated < GRAV_2_START) return;

        if (!said2) {
            log.Warning("...But gravity gets in the way!"); /* evil. */
            world.QueueDestroy(floor);
            world.Remove<GravityVolumeComponent>(gravityVolume);
            world.Add(gravityVolume, new GravityVolumeComponent
            {
                Shape = GravityShape.Sphere,
                Mode = GravityMode.Radial,
                Radius = 150f,
                Falloff = 2,
                FalloffReference = 0.07f,
                Strength = 10f,
                FalloffMinDistance = 0f
            });
            resT.LocalPosition = new Vector3d(-1,0,0);
            said2 = true;
            //physics.ApplyTorque(resomi, new Vector3(0f, 0f, 5f));
        }
        if (simulated > GRAV_2_START + 1 && !physics.IsAwake(resomi)) physics.SetAwake(resomi, true); /* stop falling asleep you narcoleptic */
    };

    nextStatus = clock.Elapsed.TotalSeconds + 1;
}

var transforms_ = world.GetSystem<TransformSystem>();

while (!backend!.CloseRequested)
{
    var screen = device.GetTargetSize(RenderTargetHandle.Screen);
    camera.OrthographicSize = screen.Height / (ArtPixelsPerUnit*Zoom);
    camera.FieldOfViewDegrees = 85;

    double now = clock.Elapsed.TotalSeconds;
    world.Tick((float)(now - last));
    last = now;

    if (now >= nextStatus)
    {
        log.Debug($"RESOMI STATUS... pos: {resT.LocalPosition}, rot: {resT.LocalRotation}, {world.GetSystem<PhysicsSystem>().IsAwake(resomi)}");
        nextStatus = now + 1;
    }

    var (resPos, resRot) = transforms_.GetExactPose(resomi);
    transforms_.SetExactPose(eye, resPos+new Vector3d(0, 0, 1), Quaternion.Identity);

    if (ResomiTextPrint)
    {
        transforms_.SetExactPose(resText, new WorldPosition(
            resT.Cell,
            resT.LocalPosition + Vector3d.Rotate(resRot, new Vector3d(0, -0.5, 0))
        ), resRot);
        world.Get<TextComponent>(resText).Text = $"{resT.LocalPosition} : {resT.Cell}";
    }

    renderer.Render();
}

log.Info("Bye!");
return 0;
