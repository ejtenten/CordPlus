namespace builtins {
    struct Plugin_no_reply_mention : Defaults {
        static bool start() {
            Flags.quietReplies = true;
            return true;
        }

        static void stop() { Flags.quietReplies = false; }
    };
} // namespace builtins
