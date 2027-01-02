using System;

namespace LovePlus.Scenario
{
    /// <summary>Launch adapters for the independent Context+24 statistics and
    /// Context+2c/+30/+34 flag banks. The ability Player is Context+20.</summary>
    public static class LovePlusSharedFlagProcessOwners
    {
        public static LovePlusSharedFlagCommands.Inputs ForState(ScenarioRuntime runtime,
            int contextMode, byte replay, Action validate, bool counterPresent = true)
        {
            if (runtime == null) throw new ArgumentNullException(nameof(runtime));
            var state = runtime.GameState;
            return new LovePlusSharedFlagCommands.Inputs
            {
                Replay = replay, ContextMode = contextMode,
                BitOwnerPresent = true, U8OwnerPresent = true, TimeOwnerPresent = true,
                BitState = state, U8State = state, TimeState = state,
                PlayerPresent = counterPresent,
                ClockStatistics = counterPresent ? new LovePlusLoverStatisticsState(state) : null,
                PlayerDayCounter = () => new LovePlusProgressDayCounterState(state).ReadNullable(),
                //Process+57 is the captured script clock byte, not device RTC.
                CapturedHour = () => runtime.ScriptClockHour.HasValue ? (int?)runtime.ScriptClockHour.Value : null,
                Validate = validate
            };
        }

        public static LovePlusSharedFlagCommands.Inputs ForProgression(ScenarioRuntime runtime,
            LovePlusProgressionState progression, int contextMode, byte replay, Action validate)
        {
            if (progression == null) throw new ArgumentNullException(nameof(progression));
            var input = ForState(runtime, contextMode, replay, validate);
            //Only the actual Friend root has a proved Calendar.Day -> native
            //counter projection. A legacy Lover clock cannot recover history.
            input.PlayerDayCounter = () => contextMode == 1
                ? new LovePlusProgressDayCounterState(runtime.GameState).ReadForFriend(progression)
                : new LovePlusProgressDayCounterState(runtime.GameState).ReadNullable();
            return input;
        }

        public static void BindInputs(ScenarioRuntime runtime, LovePlusSharedFlagCommands.Inputs input)
        {
            LovePlusSharedFlagCommands.Bind(runtime, input);
            LovePlusScriptRandomCommands.Bind(runtime, new LovePlusScriptRandomCommands.Inputs
            { ProcessPresent = input.ProcessPresent, Validate = input.Validate });
            LovePlusUniqueRandomCommands.Bind(runtime, new LovePlusUniqueRandomCommands.Inputs
            { ProcessPresent = input.ProcessPresent, Validate = input.Validate });
            LovePlusProcessKvsCommands.Bind(runtime, new LovePlusProcessKvsCommands.Inputs
            { ProcessPresent = input.ProcessPresent, Validate = input.Validate });
        }

        public static void BindState(ScenarioRuntime runtime, int contextMode, byte replay,
            Action validate, bool counterPresent = true) =>
            BindInputs(runtime, ForState(runtime, contextMode, replay, validate, counterPresent));

        public static void BindProgression(ScenarioRuntime runtime, LovePlusProgressionState progression,
            int contextMode, byte replay, Action validate) =>
            BindInputs(runtime, ForProgression(runtime, progression, contextMode, replay, validate));
    }
}
