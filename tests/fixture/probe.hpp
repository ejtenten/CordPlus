namespace builtins {
    struct Plugin_probe : Defaults {
        static bool start() {
#ifdef CP_TEST
            ++starts;
            return startWorks;
#else
            return true;
#endif
        }
#ifdef CP_TEST
        static void stop() { ++stops; }

        static void page(unsigned, bool) { ++events; }
#endif
    };
} // namespace builtins
