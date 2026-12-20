# Native module fixture layout

The lifecycle tests copy their compiled `belf-client-module-fixture` binary into
this versioned shape at runtime. No executable is committed here, so the test
works on Windows, macOS, and Linux with the host platform's binary name.
