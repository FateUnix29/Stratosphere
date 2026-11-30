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
using Stratosphere.Box3D;

const float Zoom = 12f;
const float ArtPixelsPerUnit = 32f;
const bool DoPhysics = false;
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
if (OperatingSystem.IsWindows()) log.Fatal("microsoft detected. you're fucked");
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
bottomComponent.Text = "Heavily inspired by RobustToolbox from Space Station 14"; bottomComponent.Font = "32px"; bottomComponent.PixelsPerUnit = 96f; bottomComponent.Color = Color.White; bottomComponent.Scale = new Vector2(0.17f, 0.17f);

var eye = world.Spawn("eye");
world.Get<TransformComponent>(eye).LocalPosition = new Vector3d(0, 0, 1); /* no difference between 1 unit and 10 units due to orthographic */
var camera = world.Get<CameraComponent>(eye);
camera.ClearColor = Color.Black; /* so you can change it from black */

log.Info($"Showing at {Zoom} zoom! Close the window to quit.");

var clock = Stopwatch.StartNew();
double last = clock.Elapsed.TotalSeconds;

if (DoPhysics)
{
    /* but im evil. and i want more. */
    var floor = world.Spawn("tandenian"); /* IF IT WORKS IT WORKS OK */
    var floorT = world.Get<TransformComponent>(floor);
    floorT.LocalPosition = new Vector3d(0, -1, 0);
    floorT.LocalRotation = Quaternion.CreateFromYawPitchRoll(float.DegreesToRadians(0), float.DegreesToRadians(0), float.DegreesToRadians(90));
    var floorS = world.Get<SpriteComponent>(floor);
    floorS.Scale = new Vector2(1, 5);

    const float STEPS_PER_SECOND = 60.0f;

    const float PHYSICS_TIME_STEP = 1.0f/STEPS_PER_SECOND;
    //const float PHYSICS_TIME_STEP = 1.0f/0.5f;
    //const float PHYSICS_TIME_STEP = 1.0f/20.0f;
    const int SUBSTEP_COUNT = 4;

    b3WorldId worldId;
    unsafe {
        Box3DLibrary.Load();
        b3WorldDef worldDef = Box3DNative.b3DefaultWorldDef();
        worldDef.gravity = new b3Vec3 { x=0.0f, y=-1f, z=0.0f };
        worldId = Box3DNative.b3CreateWorld(&worldDef);

        b3BodyDef groundBodyDef = Box3DNative.b3DefaultBodyDef();
        groundBodyDef.position = new b3Pos { x=0.0, y=-1, z=0.0 };
        var rotation = Quaternion.CreateFromYawPitchRoll(float.DegreesToRadians(0), float.DegreesToRadians(-5), float.DegreesToRadians(0));
        groundBodyDef.rotation = new b3Quat { v=new b3Vec3 { x=rotation.X, y=rotation.Y, z=rotation.Z }, s=rotation.W };
        b3BodyId groundId = Box3DNative.b3CreateBody(worldId, &groundBodyDef);
        b3BoxHull groundBox = Box3DNative.b3MakeBoxHull(1f, 0.25f, 0.001f);
        b3ShapeDef groundShapeDef = Box3DNative.b3DefaultShapeDef();
        Box3DNative.b3CreateHullShape(groundId, &groundShapeDef, &groundBox.@base);

        b3BodyDef bodyDef = Box3DNative.b3DefaultBodyDef();
        bodyDef.type = b3BodyType.b3_dynamicBody;
        //bodyDef.position = new b3Pos { x=resT.LocalPosition.X, y=resT.LocalPosition.Y, z=resT.LocalPosition.Z };
        bodyDef.position = new b3Pos { x=-0.6, y=0, z=0 };
        b3BodyId bodyId = Box3DNative.b3CreateBody(worldId, &bodyDef);

        b3BoxHull dynamicBox = Box3DNative.b3MakeBoxHull(1f, 0.5f, 0.1f);
        b3ShapeDef shapeDef = Box3DNative.b3DefaultShapeDef();
        shapeDef.density = 1.0f;
        shapeDef.baseMaterial.friction = 1.0f;

        Box3DNative.b3CreateHullShape(bodyId, &shapeDef, &dynamicBox.@base);

        ulong step = 0;

        var physicsThread = new Thread(() =>
        {
            while (!backend!.CloseRequested)
            {
                Box3DNative.b3World_Step(worldId, PHYSICS_TIME_STEP, SUBSTEP_COUNT);

                var pos = Box3DNative.b3Body_GetPosition(bodyId);
                var rot = Box3DNative.b3Body_GetRotation(bodyId);

                var floorPos = Box3DNative.b3Body_GetPosition(groundId);

                resT.LocalPosition = new Vector3d(pos.x, pos.y, pos.z);
                resT.LocalRotation = new Quaternion(rot.v.x, rot.v.y, rot.v.z, rot.s);

                floorT.LocalPosition = new Vector3d(floorPos.x, floorPos.y, floorPos.z);

                //var floorRot = Box3DNative.b3Body_GetRotation(groundId); floorT.LocalRotation = new Quaternion(floorRot.v.x, floorRot.v.y, floorRot.v.z, floorRot.s);

                if (step % STEPS_PER_SECOND == 0)
                    log.Debug($"RESOMI STATUS... pos: {resT.LocalPosition}, rot: {resT.LocalRotation}");

                step++;
                Thread.Sleep(TimeSpan.FromSeconds(PHYSICS_TIME_STEP));
                
            }
            log.Debug("Physics thread is quitting.");
        });
        physicsThread.Start();
    }
}


while (!backend!.CloseRequested)
{
    var screen = device.GetTargetSize(RenderTargetHandle.Screen);
    camera.OrthographicSize = screen.Height / (ArtPixelsPerUnit*Zoom);
    camera.FieldOfViewDegrees = 90;

    double now = clock.Elapsed.TotalSeconds;
    world.Tick((float)(now - last));
    last = now;

    renderer.Render();
}

log.Info("Bye!");
return 0;
