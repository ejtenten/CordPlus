namespace builtins {
    struct Plugin_no_reply_mention : Defaults {
        static constexpr Panel panel = Panel::Replies;

        static bool start() {
            Flags.quietReplies = true;
            return true;
        }

        static void stop() { Flags.quietReplies = false; }
    };
} // namespace builtins
