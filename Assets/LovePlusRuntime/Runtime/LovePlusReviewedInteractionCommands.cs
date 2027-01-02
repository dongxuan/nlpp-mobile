using System;
using UnityEngine;

namespace LovePlus.Scenario
{
    public interface IScenarioMessageVisibilitySink
    {
        void SetNativeMessageVisibility(ScenarioRuntime owner, byte visible);
    }

    public interface IScenarioGyroInputSource
    {
        bool Enabled { get; }
        void SetEnabled(bool enabled);
    }

    public interface IScenarioGyroInputProvider
    {
        IScenarioGyroInputSource GetGyroInputSource(ScenarioRuntime owner);
    }

    /// <summary>Actual platform channel, never a persisted native-value key.</summary>
    public sealed class UnityScenarioGyroInputSource : IScenarioGyroInputSource
    {
        private static readonly LovePlusGyroHardwareLeases hardwareLeases = new LovePlusGyroHardwareLeases(
            () => Input.gyro.enabled, enabled => Input.gyro.enabled = enabled);
        public static readonly UnityScenarioGyroInputSource Instance = new UnityScenarioGyroInputSource();
        public static readonly LovePlusNativeGyroInputState NativeState = new LovePlusNativeGyroInputState(Instance, ReadAttitude);
        public static LovePlusNativeCameraUiInputOwner ExistingCameraUiOwner { get; private set; }
        public static LovePlusNativeCameraUiInputOwner AcquireCameraUiOwner()
        {
            if(ExistingCameraUiOwner!=null)return ExistingCameraUiOwner;
            var owner=new LovePlusNativeCameraUiInputOwner();
            ExistingCameraUiOwner=owner;
            NativeState.ObservePresentation(owner, owner.Mode);
            owner.Destroyed+=()=>
            {
                if(!ReferenceEquals(ExistingCameraUiOwner,owner))return;
                ExistingCameraUiOwner=null;
            };
            return owner;
        }
        private IDisposable nativeLease;
        public static IDisposable AcquireHardware() => SystemInfo.supportsGyroscope ? hardwareLeases.Acquire() : null;
        private static Quaternion? ReadAttitude()
        {
            if (!SystemInfo.supportsGyroscope || !Input.gyro.enabled) return null;
            var sample = Input.gyro.attitude;
            var squaredLength = Quaternion.Dot(sample, sample);
            if (!(squaredLength > 0f) || float.IsInfinity(squaredLength)) return null;
            //The platform sensor uses a right-handed frame. Keep calibration
            //and live samples in this same converted, normalized frame.
            return new Quaternion(sample.x, sample.y, -sample.z, -sample.w).normalized;
        }
        public bool Enabled => SystemInfo.supportsGyroscope && Input.gyro.enabled;
        public void SetEnabled(bool enabled)
        {
            if (!SystemInfo.supportsGyroscope)
            {
                //Request/depth bytes belong to NativeState, independently of
                //whether this platform can supply a physical attitude sample.
                return;
            }
            if (enabled)
            {
                nativeLease ??= AcquireHardware();
            }
            else { nativeLease?.Dispose(); nativeLease = null; }
        }
    }

    public static class LovePlusReviewedInteractionCommands
    {
        private sealed class AbsentGyroInputSource : IScenarioGyroInputSource
        {
            public bool Enabled => false;
            public void SetEnabled(bool enabled) { }
        }
        private static ScenarioCommandResult CheckLegacyPersonToStart(NativeCommandContext context)
        {
            if (context.Arguments.Count == 0) return ScenarioCommandResult.Completed(1);
            var runtime = context.Runtime;
            var relationshipPresent = LovePlusRelationshipParameterCommands.TryGetBoundInputs(runtime, out var input);
            input?.Validate?.Invoke();
            if (input?.ProcessPresent == false ||
                !relationshipPresent && LovePlusScriptProcessCommands.GetProcess(runtime) == null)
                return ScenarioCommandResult.Completed(1);
            var level = relationshipPresent
                ? LovePlusRelationshipParameterCommands.FeelingLevel(input, context.RequireLastArgument()) : 0u;
            var eyes = unchecked((int)(LovePlusProcessPersonEyesCommands.ForProcess(runtime)?.Value ?? 0u));
            // 40373c defaults to allowed and compares signed Process+1e4.
            return ScenarioCommandResult.Completed(eyes < (level is 3 or 4 ? 4 : 3) ? 1u : 0u);
        }

        internal static ScenarioCommandResult ExecuteNaughtyEnd(NativeCommandContext context)
        {
            var process = LovePlusScriptProcessCommands.GetProcess(context.Runtime);
            if (process?.HasInteractionOwner != true)
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            var child = process.InteractionLegacyState;
            if (child == null) return ScenarioCommandResult.Completed(0);

            // 403b20 -> 57893c uses the current manager's D3/D4 slots.
            child.NaughtyTasks.Retire();
            return ScenarioCommandResult.Completed(1);
        }

        internal static ScenarioCommandResult ExecuteNaughtyStatus(NativeCommandContext context)
        {
            var process = LovePlusScriptProcessCommands.GetProcess(context.Runtime);
            return ScenarioCommandResult.Completed(process?.HasInteractionOwner == true
                ? process.InteractionLegacyState?.ReadNaughtyStatus() ?? 0u
                : (uint)context.Arguments.Count);
        }

        public static void ConfigureDefault(NativeCommandRegistry commands, IScenarioPresentationSink presentation,
            IScenarioGyroInputSource gyro = null)
        {
            if (commands == null) throw new ArgumentNullException(nameof(commands));
            var absent = new AbsentGyroInputSource();
            IScenarioGyroInputSource Input(NativeCommandContext context) => gyro ??
                (presentation as IScenarioGyroInputProvider)?.GetGyroInputSource(context.Runtime) ?? absent;
            commands.Register(231, context => ScenarioCommandResult.Completed(
                context.Runtime.LoverScriptProcess?.Situation == 1 ? 1u : 0u), replace: true);
            LovePlusLoverScriptProcessState Process(NativeCommandContext context) =>
                context.Runtime.LoverScriptProcess ?? context.Runtime.LoverDateStageContext?.Process;
            commands.Register(217, context =>
            {
                var process = Process(context);
                if (process?.HasInteractionOwner != true) return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
                process.InteractionLegacyState?.InitializeNativeIdleStartMode();
                return ScenarioCommandResult.Completed(1u);
            }, replace: true);
            commands.Register(218, context =>
            {
                var process = Process(context);
                if (process?.HasInteractionOwner != true) return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
                process.InteractionLegacyState?.InitializeNativeIdleStartMode();
                return ScenarioCommandResult.Completed(1u);
            }, replace: true);
            commands.Register(219, context =>
            {
                var process = Process(context);
                return ScenarioCommandResult.Completed(process?.HasInteractionOwner == true
                    ? process.InteractionLegacyState?.SkinshipPhase ?? 0u
                    : (uint)context.Arguments.Count);
            }, replace: true);
            commands.Register(220, context =>
            {
                var process = Process(context);
                return ScenarioCommandResult.Completed(process?.HasInteractionOwner == true &&
                    process.InteractionLegacyState?.CheckNaughtyTouchFinished() == true ? 1u : 0u);
            }, replace: true);
            commands.Register(223, context => ScenarioCommandResult.Completed(
                Process(context)?.InteractionLegacyState?.StartMode ?? 0u), replace: true);
            commands.Register(229, CheckLegacyPersonToStart, replace: true);
            commands.Register(235, context =>
            {
                var process = Process(context);
                return ScenarioCommandResult.Completed(process?.HasInteractionOwner == true
                    ? process.InteractionLegacyState?.Success ?? 0u
                    : (uint)context.Arguments.Count);
            }, replace: true);
            commands.Register(862, context =>
            {
                var process = LovePlusScriptProcessCommands.GetProcess(context.Runtime);
                if (process?.HasInteractionOwner != true) return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
                var child = process.InteractionLegacyState;
                if (child != null)
                {
                    // A fallback controller mode alone does not identify an active interaction.
                    process.StartLowerMotion(context, presentation as IScenarioSkinshipLowerMotionSource);
                    if (child.Mode != 1 && child.Mode != 2)
                        child.Mode = (byte)((context.Arguments.Count > 0 ? context.Arguments[0] : 0u) == 0u ? 1 : 2);
                    child.Success = 0;
                    child.SkinshipPhase = 9;
                    if (child.Mode == 2) child.SecondControllerState = 35;
                    else child.FirstControllerState = 8;
                }
                return ScenarioCommandResult.Completed(1u);
            }, replace: true);
            commands.Register(863, context =>
            {
                var process = LovePlusScriptProcessCommands.GetProcess(context.Runtime);
                process?.SkinshipControl?.RecheckLowerMotion();
                return ScenarioCommandResult.Completed(process?.HasInteractionOwner == true ? 1u : (uint)context.Arguments.Count);
            }, replace: true);
            commands.Register(865, ExecuteNaughtyStatus, replace: true);
            commands.Register(237, context => ScenarioCommandResult.Completed(
                unchecked((uint)(Process(context)?.InteractionLegacyState?.SkinshipSituation ?? 0))), replace: true);
            //The third dispatcher leaves arity untouched without Process+110.
            foreach (var id in new uint[] { 234, 262 })
                commands.Register(id, context =>
                {
                    var process=Process(context); var child=process?.InteractionLegacyState;
                    if(child==null)return ScenarioCommandResult.Completed(process?.HasInteractionOwner==true?0u:(uint)context.Arguments.Count);
                    return ScenarioCommandResult.Completed(unchecked((uint)(id==234?child.LastTouchPosition:child.KissEnding)));
                }, replace: true);
            commands.Register(864, ExecuteNaughtyEnd, replace: true);
            commands.Register(1075, context =>
            {
                if (context.Arguments.Count != 0)
                    (presentation as IScenarioMessageVisibilitySink)?.SetNativeMessageVisibility(context.Runtime,
                        context.RequireLastArgument() == 0 ? (byte)0 : (byte)1);
                return ScenarioCommandResult.Completed((uint)context.Arguments.Count);
            }, replace: true);
            commands.Register(1094, context => ScenarioCommandResult.Completed(Input(context).Enabled ? 1u : 0u), replace: true);
            commands.Register(1095, context => { Input(context).SetEnabled(true); return ScenarioCommandResult.Completed(1); }, replace: true);
            commands.Register(1096, context => { Input(context).SetEnabled(false); return ScenarioCommandResult.Completed(0); }, replace: true);
            commands.Register(1141, context =>
            {
                var host = context.Runtime.LoverSkinshipHost;
                return ScenarioCommandResult.Completed(host == null ? (uint)context.Arguments.Count : host.SetNativeFeedbackVisibility(true));
            }, replace: true);
            commands.Register(1142, context =>
            {
                var host = context.Runtime.LoverSkinshipHost;
                return ScenarioCommandResult.Completed(host == null ? (uint)context.Arguments.Count : host.SetNativeFeedbackVisibility(false));
            }, replace: true);
        }
    }
}
