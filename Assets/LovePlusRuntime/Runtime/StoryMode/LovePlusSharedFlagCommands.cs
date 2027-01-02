using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace LovePlus.Scenario
{
    /// <summary>Retail76..81/664/1181 against this Process's independent
    /// Bit, U8 and TIME owners. Stored clocks do not replace observed inputs.</summary>
    public static class LovePlusSharedFlagCommands
    {
        public sealed class Inputs
        {
            public bool ProcessPresent = true;
            public byte Replay;
            //Null means the launching host has not observed this pointer.
            public bool? BitOwnerPresent, U8OwnerPresent, TimeOwnerPresent, PlayerPresent;
            public ScenarioGameState BitState, U8State, TimeState;
            //Context+98 -> signed Process+e4. This is not Replay+298.
            public int? ContextMode;
            //Actual Process+70 -> Player+24 progress counter, independent of
            //the root Clock and the captured Process calendar date.
            public Func<uint?> PlayerDayCounter;
            // A synthetic day provider alone does not bind the writable Process+70 owner.
            internal LovePlusLoverStatisticsState ClockStatistics;
            public Func<int?> CapturedHour;
            public Action Validate;
        }

        private sealed class Binding
        {
            public Inputs Inputs;
            public ScenarioGameState State;
            public LovePlusLoverScriptProcessState Process;
            public LovePlusLoverDateStageContext Stage;
        }

        private static readonly ConditionalWeakTable<ScenarioRuntime, Binding> bindings = new();
        private static readonly uint[] ids = { 76, 77, 78, 79, 80, 81, 664, 1181 };
        public static IReadOnlyList<uint> Ids => ids;

        //Original7abb64: all low24 index bits participate in the bounds check.
        //The last four banks include script/history bits, not only gameplay bits.
        private static readonly uint[,] bitBanks =
        {
            { 0x04000000, 1697 }, { 0x01000000, 79 },
            { 0x02000000, 78 }, { 0x03000000, 78 },
            { 0x90000000, 3356 }, { 0x94000000, 15564 },
            { 0x8b000000, 15663 }, { 0x81000000, 15544 }
        };

        public static void Bind(ScenarioRuntime runtime, Inputs inputs)
        {
            if (runtime == null || inputs == null) throw new ArgumentNullException();
            bindings.Remove(runtime);
            bindings.Add(runtime, new Binding { Inputs = inputs, State = runtime.GameState,
                Process = runtime.LoverScriptProcess ?? runtime.LoverDateStageContext?.Process,
                Stage = runtime.LoverDateStageContext });
        }

        public static bool TryGetConfigurationInputs(ScenarioRuntime runtime, out Inputs inputs)
        {
            if (runtime == null) throw new ArgumentNullException(nameof(runtime));
            if (!bindings.TryGetValue(runtime, out var binding)) { inputs = null; return false; }
            inputs = binding.Inputs;
            return true;
        }

        public static bool TryGetBoundInputs(ScenarioRuntime runtime, out Inputs inputs)
        {
            if (!TryGetConfigurationInputs(runtime, out inputs)) return false;
            var binding = bindings.GetValue(runtime, _ => throw new InvalidOperationException());
            if (!ReferenceEquals(binding.State, runtime.GameState) ||
                !ReferenceEquals(binding.Process, runtime.LoverScriptProcess ?? runtime.LoverDateStageContext?.Process) ||
                !ReferenceEquals(binding.Stage, runtime.LoverDateStageContext) || binding.Stage?.IsDisposed == true)
                throw new InvalidOperationException("Shared flags belong to a retired ScriptProcess.");
            return true;
        }

        //Other already implemented native bodies (meal/cooking writers) read
        //the same Process+70. An explicit absent pointer is0; unknown is null.
        public static uint? ReadProgressDayCounter(ScenarioRuntime runtime)
        {
            if (!TryGetBoundInputs(runtime, out var input)) throw Unknown("statistics owner binding");
            input.Validate?.Invoke();
            if (!input.ProcessPresent) throw Unknown("active Process for statistics counter");
            return Present(input.PlayerPresent, "statistics") ? input.PlayerDayCounter?.Invoke() : 0u;
        }

        public static void ConfigureDefault(NativeCommandRegistry commands)
        {
            if (commands == null) throw new ArgumentNullException(nameof(commands));
            foreach (var id in ids) commands.Register(id, Execute, replace: true);
        }

        public static void Configure(NativeCommandRegistry commands, Inputs inputs, params uint[] selectedIds)
        {
            if (commands == null || inputs == null) throw new ArgumentNullException();
            foreach (var id in SelectIds(selectedIds))
                commands.Register(id, c => Execute(c, inputs), replace: true);
        }

        public static void Configure(NativeCommandRegistry commands, ScenarioRuntime runtime, Inputs inputs,
            params uint[] selectedIds)
        {
            if (commands == null) throw new ArgumentNullException(nameof(commands));
            Bind(runtime, inputs);
            foreach (var id in SelectIds(selectedIds)) commands.Register(id, c =>
            {
                if (!ReferenceEquals(c.Runtime, runtime))
                    throw new InvalidOperationException("Shared flags belong to another VM.");
                return Execute(c);
            }, replace: true);
        }

        private static uint[] SelectIds(uint[] selectedIds)
        {
            if (selectedIds == null || selectedIds.Length == 0) return ids;
            foreach (var id in selectedIds)
                if (Array.IndexOf(ids, id) < 0) throw new ArgumentOutOfRangeException(nameof(selectedIds));
            return selectedIds;
        }

        public static ScenarioCommandResult Execute(NativeCommandContext command)
        {
            if (command == null) throw new ArgumentNullException(nameof(command));
            if (!HasArity(command)) return Missing(command);
            if (TryGetBoundInputs(command.Runtime, out var input)) return Execute(command, input);
            if (command.Runtime.LoverScriptProcess != null || command.Runtime.LoverDateStageContext != null)
                throw Unknown("shared flag owner binding");
            //A standalone VM is an explicit component Process with its own
            //flag banks. Its constructor has replay/e4=0 and no statistics
            //pointer. It does not borrow another scene's saved TIME clock.
            return Execute(command, new Inputs
            {
                BitOwnerPresent = true, U8OwnerPresent = true, TimeOwnerPresent = true,
                BitState = command.GameState, U8State = command.GameState, TimeState = command.GameState,
                PlayerPresent = false, ContextMode = 0
            });
        }

        public static ScenarioCommandResult Execute(NativeCommandContext command, Inputs input)
        {
            if (command == null) throw new ArgumentNullException(nameof(command));
            if (!HasArity(command)) return Missing(command);
            input?.Validate?.Invoke();
            if (input?.ProcessPresent != true) return Missing(command);
            var native = command.Operation.function_id;
            var argc = (uint)command.Arguments.Count;
            var flag = command.RequireLastArgument();
            switch (native)
            {
                case 76:
                    if (input.Replay != 0 || !Present(input.BitOwnerPresent, "Bit")) return Done(argc);
                    var bitState = Owner(input.BitState, "Bit");
                    if (ContainsBitFlag(flag))
                        //Keep the actual write event, including value0. The real
                        //Home history adapter observes76; load/reset do not.
                        bitState.WriteBitFlag(flag, Previous(command));
                    return Done(argc);
                case 77:
                    if (!Present(input.BitOwnerPresent, "Bit")) return Done(0);
                    var readBits = Owner(input.BitState, "Bit");
                    return Done(ContainsBitFlag(flag) ? readBits.ReadBitFlag(flag) : 0u);
                case 78:
                    //Only replay1 is blocked here.76/80/81/1181 block every
                    //nonzero replay value; these gates must not be combined.
                    if (input.Replay == 1 || !Present(input.U8OwnerPresent, "U8")) return Done(argc);
                    var bytes = Owner(input.U8State, "U8");
                    if (LovePlusFriendByteFlagTable.Contains(flag)) bytes.WriteU8Flag(flag, Previous(command));
                    return Done(argc);
                case 79:
                    if (!Present(input.U8OwnerPresent, "U8")) return Done(0);
                    var readBytes = Owner(input.U8State, "U8");
                    return Done(LovePlusFriendByteFlagTable.Contains(flag) ? readBytes.ReadU8Flag(flag) : 0u);
                case 80:
                    if (input.Replay != 0 || !Present(input.U8OwnerPresent, "U8")) return Done(argc);
                    var counters = Owner(input.U8State, "U8");
                    if (LovePlusFriendByteFlagTable.Contains(flag))
                    {
                        //25c944 uses wrapping32-bit ADD, signed comparison,
                        //then0..255 clamp. A long sum or byte cast disagrees.
                        var sum = unchecked((int)(counters.ReadU8Flag(flag) + Previous(command)));
                        counters.WriteU8Flag(flag, (uint)Math.Max(0, Math.Min(255, sum)));
                    }
                    return Done(argc);
                case 81:
                    if (input.Replay != 0 || !Present(input.TimeOwnerPresent, "TIME")) return Done(argc);
                    var time = Owner(input.TimeState, "TIME");
                    var mode = SignedByte(input.ContextMode, "Process+e4");
                    //3f8e78 supplies0 when the actual Player pointer is absent.
                    var day = Present(input.PlayerPresent, "statistics") ? input.PlayerDayCounter?.Invoke() : 0u;
                    LovePlusFriendTimeFlags.AddWithProgressDay(time, flag, Previous(command), day, unchecked((byte)mode));
                    return Done(argc);
                case 664:
                    //This query does not pre-clear its result. Missing Process,
                    //TIME or Player preserves opcode87 arity (one for formal).
                    if (!Present(input.TimeOwnerPresent, "TIME")) return Done(argc);
                    var queryTime = Owner(input.TimeState, "TIME");
                    if (!Present(input.PlayerPresent, "statistics")) return Done(argc);
                    var queryDay = input.PlayerDayCounter?.Invoke();
                    var queryMode = SignedByte(input.ContextMode, "Process+e4");
                    var hour = SignedByte(input.CapturedHour?.Invoke(), "Process+57");
                    return Done(LovePlusFriendTimeFlags.IsEnabledWithProgressDay(queryTime, flag, queryDay, hour,
                        unchecked((byte)queryMode)) ? 1u : 0u);
                case 1181:
                    if (input.Replay != 0 || !Present(input.TimeOwnerPresent, "TIME")) return Done(argc);
                    LovePlusFriendTimeFlags.Clear(Owner(input.TimeState, "TIME"), flag);
                    return Done(argc);
                default: throw new ArgumentOutOfRangeException(nameof(command));
            }
        }

        internal static bool ContainsBitFlag(uint flag)
        {
            for (var i = 0; i < bitBanks.GetLength(0); i++)
                if ((flag & 0xff000000u) == bitBanks[i, 0])
                    return (flag & 0x00ffffffu) < bitBanks[i, 1];
            return false;
        }

        private static bool HasArity(NativeCommandContext command)
        {
            switch (command.Operation.function_id)
            {
                case 77: case 79: case 664: return command.Arguments.Count > 0;
                case 76: case 78: case 80: case 81: case 1181: return command.Arguments.Count >= 2;
                default: throw new ArgumentOutOfRangeException(nameof(command));
            }
        }
        private static ScenarioCommandResult Missing(NativeCommandContext command) =>
            Done(command.Operation.function_id == 77 || command.Operation.function_id == 79 ?
                0u : (uint)command.Arguments.Count);
        private static uint Previous(NativeCommandContext command) => command.RequireArgument(command.Arguments.Count - 2);
        private static bool Present(bool? value, string owner) => value ?? throw Unknown(owner + " presence");
        private static ScenarioGameState Owner(ScenarioGameState state, string owner) => state ?? throw Unknown(owner + " state");
        private static int SignedByte(int? value, string field)
        {
            if (!value.HasValue) throw Unknown(field);
            if (value.Value < sbyte.MinValue || value.Value > sbyte.MaxValue)
                throw new ArgumentOutOfRangeException(field, "The actual signed byte is required.");
            return value.Value;
        }
        private static NotSupportedException Unknown(string owner) =>
            new NotSupportedException("The actual shared flag " + owner + " has not been observed.");
        private static ScenarioCommandResult Done(uint result) => ScenarioCommandResult.Completed(result);
    }
}
