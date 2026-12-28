import Darwin

// Starts Wingmate.app's own binary so that macOS checks Wingmate's permissions, not those of the
// program that called it (an AI app, Terminal, ...). It replaces this process, so stdin, stdout,
// signals and the exit code all belong to Wingmate. Wingmate.app itself stays unchanged, so the
// permissions the user gave it stay valid.
@_silgen_name("responsibility_spawnattrs_setdisclaim")
func setDisclaim(_ attr: UnsafeMutablePointer<posix_spawnattr_t?>, _ disclaim: Int32) -> Int32

func fail(_ s: String) -> Never { fputs("wingmate-launch: \(s)\n", stderr); exit(127) }

guard let home = getpwuid(getuid())?.pointee.pw_dir else { fail("cannot find the home folder") }
let app = String(cString: home) + "/Applications/Wingmate.app/Contents/MacOS/wingmate"
guard access(app, X_OK) == 0 else { fail("\(app) is missing. Run install.sh") }

var attr: posix_spawnattr_t?
guard posix_spawnattr_init(&attr) == 0,
      posix_spawnattr_setflags(&attr, Int16(POSIX_SPAWN_SETEXEC)) == 0,
      setDisclaim(&attr, 1) == 0 else { fail("cannot prepare the start") }
var argv: [UnsafeMutablePointer<CChar>?] = ([app] + CommandLine.arguments.dropFirst()).map { strdup($0) }
argv.append(nil)
fail("cannot start Wingmate: " + String(cString: strerror(posix_spawn(nil, app, nil, &attr, argv, environ))))
