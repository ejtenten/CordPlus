namespace builtins {
    struct Plugin_silent_typing : Defaults {
        static constexpr Panel panel = Panel::Typing;

        static bool start() {
            Flags.silentTyping = true;
            return true;
        }

        static void stop() { Flags.silentTyping = false; }
    };
} // namespace builtins
