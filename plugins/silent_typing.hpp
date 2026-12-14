namespace builtins {
    struct Plugin_silent_typing : Defaults {
        static bool start() {
            Flags.silentTyping = true;
            return true;
        }

        static void stop() { Flags.silentTyping = false; }
    };
} // namespace builtins
