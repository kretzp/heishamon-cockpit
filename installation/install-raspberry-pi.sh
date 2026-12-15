#!/bin/sh
set -eu
directory=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
exec sh "$directory/bootstrap-raspberry-pi.sh" "$@"
