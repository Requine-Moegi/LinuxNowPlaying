#!/usr/bin/env bash
# Copy the now-playing helper into the user bin dir and enable the systemd user unit.
set -euo pipefail

src_dir=$(unset CDPATH; cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
bin_dir="${HOME}/.local/bin"
unit_dir="${HOME}/.config/systemd/user"

if ! command -v systemctl >/dev/null 2>&1; then
  printf 'systemctl is required\n' >&2
  exit 1
fi

install -d "${bin_dir}" "${unit_dir}"
install -m 0755 "${src_dir}/linux-nowplaying.sh" "${bin_dir}/linux-nowplaying.sh"
install -m 0644 "${src_dir}/linux-nowplaying.service" "${unit_dir}/linux-nowplaying.service"
systemctl --user daemon-reload
systemctl --user enable --now linux-nowplaying.service
printf 'Installed %s\n' "${bin_dir}/linux-nowplaying.sh"
printf 'Installed %s\n' "${unit_dir}/linux-nowplaying.service"
printf 'Enabled linux-nowplaying.service\n'
