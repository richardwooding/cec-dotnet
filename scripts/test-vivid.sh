#!/bin/sh
# Run the tests, including the vivid integration tests, in a Linux container
# with the CEC and video nodes passed through. Works with podman (default) or
# docker, e.g. from macOS against the podman machine VM, or on a Linux host
# after scripts/vivid-setup.sh.
#
#   CEC_TEST_TV=/dev/cec0 CEC_TEST_PLAYBACK=/dev/cec1 \
#   CEC_TEST_VIDEO=/dev/video0 CEC_TEST_CONNECT=2 scripts/test-vivid.sh [test options]
#
# Extra arguments go to the test runner, e.g. --filter-trait Category=Vivid
# to run only the vivid tests, or --filter-method '*Hotplug*'.
# Environment:
#   CEC_TEST_TV, CEC_TEST_PLAYBACK   required
#   CEC_TEST_VIDEO, CEC_TEST_CONNECT optional, enable the hotplug tests
#   CEC_TEST_CTRL                    optional, the "is connected to" control id
#   CONTAINER   container tool (default podman)
#   IMAGE       .NET SDK image (default mcr.microsoft.com/dotnet/sdk:10.0)
#   PLATFORM    image platform (default linux/<host arch>)
#   VOLUME_PREFIX  prefix of the NuGet and build cache volumes (default cec-dotnet)
set -eu

: "${CEC_TEST_TV:?set CEC_TEST_TV, e.g. /dev/cec0}"
: "${CEC_TEST_PLAYBACK:?set CEC_TEST_PLAYBACK, e.g. /dev/cec1}"
CONTAINER=${CONTAINER:-podman}
IMAGE=${IMAGE:-mcr.microsoft.com/dotnet/sdk:10.0}
VOLUME_PREFIX=${VOLUME_PREFIX:-cec-dotnet}
if [ -z "${PLATFORM:-}" ]; then
	case $(uname -m) in
	arm64 | aarch64) PLATFORM=linux/arm64 ;;
	*) PLATFORM=linux/amd64 ;;
	esac
fi

root=$(cd "$(dirname "$0")/.." && pwd)

devices="--device $CEC_TEST_TV --device $CEC_TEST_PLAYBACK"
envs="-e CEC_TEST_TV=$CEC_TEST_TV -e CEC_TEST_PLAYBACK=$CEC_TEST_PLAYBACK -e CEC_TEST_REQUIRE=1"
if [ -n "${CEC_TEST_VIDEO:-}" ]; then
	devices="$devices --device $CEC_TEST_VIDEO"
	envs="$envs -e CEC_TEST_VIDEO=$CEC_TEST_VIDEO -e CEC_TEST_CONNECT=${CEC_TEST_CONNECT:?set CEC_TEST_CONNECT with CEC_TEST_VIDEO}"
fi
if [ -n "${CEC_TEST_CTRL:-}" ]; then
	envs="$envs -e CEC_TEST_CTRL=$CEC_TEST_CTRL"
fi
if [ -n "${CEC_TEST_PROBE_RECLAIM:-}" ]; then
	envs="$envs -e CEC_TEST_PROBE_RECLAIM=$CEC_TEST_PROBE_RECLAIM"
fi

# The source is mounted read-only; named volumes hold the NuGet cache and the
# Linux build (--artifacts-path), so the host's bin/ and obj/ are untouched
# and reruns are fast. label=disable: SELinux would otherwise deny the
# container access to the device nodes.
# shellcheck disable=SC2086
exec "$CONTAINER" run --rm --platform "$PLATFORM" $devices $envs \
	--security-opt label=disable \
	-e DOTNET_CLI_TELEMETRY_OPTOUT=1 -e DOTNET_NOLOGO=1 \
	-v "$root:/src:ro" -w /src \
	-v "$VOLUME_PREFIX-nuget:/root/.nuget/packages" \
	-v "$VOLUME_PREFIX-artifacts:/artifacts" \
	"$IMAGE" dotnet test --project tests/CecPlayback.Tests/CecPlayback.Tests.csproj \
	--artifacts-path /artifacts "$@"
