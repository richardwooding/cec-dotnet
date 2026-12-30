#!/bin/sh
# Set up the kernel's vivid driver on a Linux host for the integration
# tests: one HDMI input (the TV) wired to one HDMI output (the playback
# device), each with a CEC adapter on a shared virtual bus.
#
#   scripts/vivid-setup.sh            # prints export lines on stdout
#   eval "$(scripts/vivid-setup.sh)"  # or set them in this shell
#   dotnet test --project tests/CecPlayback.Tests/CecPlayback.Tests.csproj --filter-trait Category=Vivid
#
# Needs root (it uses sudo when not run as root), the vivid module
# (Ubuntu up to 24.04: linux-modules-extra-$(uname -r)) and v4l-utils (cec-ctl,
# v4l2-ctl). If vivid is already loaded it is used as it is; unload it with
# "sudo modprobe -r vivid" to start over. VIVID_INSTANCE picks the vivid
# instance to use (default 000). The device nodes are made world-readable
# and writable so the tests can run unprivileged: do this on a test machine
# only.
set -eu

instance=${VIVID_INSTANCE:-000}
sudo=
if [ "$(id -u)" -ne 0 ]; then
	sudo=sudo
fi
log() { echo "vivid-setup: $*" >&2; }

for tool in cec-ctl v4l2-ctl; do
	command -v "$tool" >/dev/null || {
		log "$tool not found: install v4l-utils"
		exit 1
	}
done

if [ -d /sys/module/vivid ]; then
	log "vivid is already loaded; using it"
else
	# node_types 0x101: a video capture and a video output node.
	# input_types 0x03: input 0 is HDMI. output_types 0x01: output 0 is HDMI.
	log "loading vivid"
	$sudo modprobe vivid n_devs=1 node_types=0x101 \
		num_inputs=1 input_types=0x03 num_outputs=1 output_types=0x01
	if command -v udevadm >/dev/null; then
		$sudo udevadm settle
	else
		sleep 1
	fi
fi

# The capture node: /sys/class/video4linux/videoN/name is vivid-NNN-vid-cap.
video=
for d in /sys/class/video4linux/video*; do
	if [ "$(cat "$d/name")" = "vivid-$instance-vid-cap" ]; then
		video=/dev/$(basename "$d")
		break
	fi
done
[ -n "$video" ] || {
	log "no vivid-$instance-vid-cap video node"
	exit 1
}

# The CEC adapters are named vivid-NNN-vid-cap0 (input) and -vid-out0
# (output); sysfs does not show the name, cec-ctl does.
access() { $sudo chmod 0666 "$1" || log "cannot chmod $1; the tests need read/write access"; }
access "$video"
tv=
playback=
for dev in /dev/cec*; do
	name=$($sudo cec-ctl -d "$dev" | sed -n 's/^[[:space:]]*Adapter Name[[:space:]]*: //p')
	case $name in
	"vivid-$instance-vid-cap0") tv=$dev ;;
	"vivid-$instance-vid-out0") playback=$dev ;;
	esac
done
[ -n "$tv" ] && [ -n "$playback" ] || {
	log "no CEC adapters for vivid instance $instance (is CONFIG_VIDEO_VIVID_CEC enabled?)"
	exit 1
}
access "$tv"
access "$playback"

# Newer kernels wire inputs to outputs with a menu control on the
# capture node; older ones put all of an instance's adapters on one bus.
ctrl="hdmi_${instance}_0_is_connected_to"
connect=$(v4l2-ctl -d "$video" -L | awk -v c="$ctrl" -v out="Output HDMI $instance-0" '
	$1 == c { in_ctrl = 1; next }
	in_ctrl && /^[[:space:]]+[0-9]+: / {
		v = $1; sub(":", "", v); $1 = ""; sub(/^ /, "")
		if ($0 == out) { print v; exit }
		next
	}
	{ in_ctrl = 0 }')
if [ -n "$connect" ]; then
	v4l2-ctl -d "$video" --set-ctrl "$ctrl=$connect"
	log "connected HDMI input $instance-0 to output $instance-0 ($ctrl=$connect)"
else
	log "no $ctrl control: assuming the input and output share a bus; hotplug test disabled"
fi

# Give the output a moment to pick up its physical address.
i=0
until cec-ctl -d "$playback" | grep -q 'Physical Address[[:space:]]*: 1\.0\.0\.0'; do
	i=$((i + 1))
	if [ "$i" -ge 50 ]; then
		log "$playback has no physical address 1.0.0.0"
		exit 1
	fi
	sleep 0.1
done

echo "export CEC_TEST_TV=$tv"
echo "export CEC_TEST_PLAYBACK=$playback"
if [ -n "$connect" ]; then
	echo "export CEC_TEST_VIDEO=$video"
	echo "export CEC_TEST_CONNECT=$connect"
fi
