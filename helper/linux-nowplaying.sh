#!/usr/bin/env bash
# Write MPRIS now-playing JSON for the LinuxNowPlaying plugin.
# Follows playerctl metadata (format includes status) and playback status.
# Output: $XDG_RUNTIME_DIR/linux-nowplaying/nowplaying.json
# Fallback: /tmp/linux-nowplaying/nowplaying.json

set -u
set -o pipefail

if [[ -z "${LANG:-}" || "${LANG}" == "C" || "${LANG}" == "POSIX" ]]; then
  export LANG=C.UTF-8
  export LC_CTYPE=C.UTF-8
fi

if [[ -n "${XDG_RUNTIME_DIR:-}" && -d "${XDG_RUNTIME_DIR}" ]]; then
  out_dir="${XDG_RUNTIME_DIR}/linux-nowplaying"
else
  out_dir="/tmp/linux-nowplaying"
fi
mkdir -p "${out_dir}" || exit 1
out_file="${out_dir}/nowplaying.json"

sep=$'\x1f'
meta_format="{{playerName}}${sep}{{status}}${sep}{{title}}${sep}{{artist}}${sep}{{album}}"

cur_player=""
cur_title=""
cur_artist=""
cur_album=""
last_signature=""

meta_pid=""
stat_pid=""
meta_fd=""
stat_fd=""
work=""
meta_fifo=""
stat_fifo=""

json_escape() {
  local s=$1
  local out="" c o
  local -i i
  for ((i = 0; i < ${#s}; i++)); do
    c=${s:i:1}
    case "${c}" in
      \\) out+="\\\\" ;;
      '"') out+='\"' ;;
      $'\b') out+='\b' ;;
      $'\f') out+='\f' ;;
      $'\n') out+='\n' ;;
      $'\r') out+='\r' ;;
      $'\t') out+='\t' ;;
      *)
        if [[ "${c}" == "'" ]]; then
          o=39
        else
          printf -v o '%d' "'${c}"
        fi
        if ((o < 32)); then
          printf -v out '%s\\u%04x' "${out}" "${o}"
        else
          out+="${c}"
        fi
        ;;
    esac
  done
  printf '%s' "${out}"
}

normalize_status() {
  case "$1" in
    Playing | playing) printf 'Playing' ;;
    Paused | paused) printf 'Paused' ;;
    *) printf 'Stopped' ;;
  esac
}

write_file() {
  local player=$1 title=$2 artist=$3 album=$4 status=$5
  local now_ms ep et ea eb es tmp
  now_ms=$(date +%s%3N)
  if [[ ! "${now_ms}" =~ ^[0-9]+$ ]]; then
    now_ms="$(date +%s)000"
  fi
  ep=$(json_escape "${player}")
  et=$(json_escape "${title}")
  ea=$(json_escape "${artist}")
  eb=$(json_escape "${album}")
  es=$(json_escape "${status}")
  tmp="${out_file}.tmp.${BASHPID}"
  if printf '{"player":"%s","title":"%s","artist":"%s","album":"%s","status":"%s","updatedUnixMs":%s}\n' \
    "${ep}" "${et}" "${ea}" "${eb}" "${es}" "${now_ms}" >"${tmp}"; then
    mv -f "${tmp}" "${out_file}"
    return 0
  fi
  rm -f "${tmp}"
  return 1
}

update_state() {
  local player=$1 title=$2 artist=$3 album=$4 status signature
  status=$(normalize_status "$5")
  signature="${player}${sep}${title}${sep}${artist}${sep}${album}${sep}${status}"
  if [[ "${signature}" == "${last_signature}" ]]; then
    return 0
  fi
  if write_file "${player}" "${title}" "${artist}" "${album}" "${status}"; then
    cur_player=${player}
    cur_title=${title}
    cur_artist=${artist}
    cur_album=${album}
    last_signature=${signature}
  fi
}

write_stopped() {
  update_state "" "" "" "" "Stopped"
}

on_metadata() {
  local line=$1 player status title artist album
  [[ -z "${line}" ]] && return 0
  IFS="${sep}" read -r player status title artist album <<<"${line}"
  player=${player//$'\r'/}
  status=${status//$'\r'/}
  update_state "${player:-}" "${title:-}" "${artist:-}" "${album:-}" "${status:-}"
}

on_status() {
  local st=$1
  st=${st//$'\r'/}
  case "${st}" in
    Playing | playing | Paused | paused | Stopped | stopped) ;;
    *) return 0 ;;
  esac
  update_state "${cur_player}" "${cur_title}" "${cur_artist}" "${cur_album}" "${st}"
}

stop_followers() {
  local pid
  for pid in "${meta_pid}" "${stat_pid}"; do
    if [[ -n "${pid}" ]] && kill -0 "${pid}" 2>/dev/null; then
      kill "${pid}" 2>/dev/null || true
    fi
  done
  for pid in "${meta_pid}" "${stat_pid}"; do
    if [[ -n "${pid}" ]]; then
      wait "${pid}" 2>/dev/null || true
    fi
  done
  meta_pid=""
  stat_pid=""
}

close_fifos() {
  if [[ -n "${meta_fd}" ]]; then
    exec {meta_fd}>&- || true
    unset meta_fd
  fi
  if [[ -n "${stat_fd}" ]]; then
    exec {stat_fd}>&- || true
    unset stat_fd
  fi
  if [[ -n "${work}" ]]; then
    rm -rf "${work}"
    work=""
  fi
}

cleanup() {
  trap - EXIT INT TERM
  stop_followers
  write_stopped || true
  close_fifos
}
trap cleanup EXIT INT TERM

open_fifos() {
  work=$(mktemp -d "${TMPDIR:-/tmp}/linux-nowplaying.XXXXXX") || exit 1
  meta_fifo="${work}/metadata"
  stat_fifo="${work}/status"
  mkfifo "${meta_fifo}" "${stat_fifo}"
}

have_players() {
  command -v playerctl >/dev/null 2>&1 || return 1
  playerctl -l >/dev/null 2>&1
}

start_followers() {
  # Writers block in open until the read end is opened below. Read-only, not RDWR.
  playerctl --follow --format "${meta_format}" metadata >"${meta_fifo}" 2>/dev/null &
  meta_pid=$!
  playerctl --follow --format '{{status}}' status >"${stat_fifo}" 2>/dev/null &
  stat_pid=$!
  [[ -z "${meta_fd:-}" ]] && unset meta_fd
  [[ -z "${stat_fd:-}" ]] && unset stat_fd
  exec {meta_fd}<"${meta_fifo}"
  exec {stat_fd}<"${stat_fifo}"
}

take_line() {
  local fd=$1 kind=$2 chunk
  chunk=""
  IFS= read -r -t 0.2 -u "${fd}" chunk || return 0
  [[ -z "${chunk}" ]] && return 0
  if [[ "${kind}" == "meta" ]]; then
    on_metadata "${chunk}"
  else
    on_status "${chunk}"
  fi
}

open_fifos

while true; do
  if ! have_players; then
    write_stopped
    sleep 1
    continue
  fi

  start_followers
  while kill -0 "${meta_pid}" 2>/dev/null && kill -0 "${stat_pid}" 2>/dev/null; do
    take_line "${meta_fd}" meta
    take_line "${stat_fd}" stat
  done

  take_line "${meta_fd}" meta || true
  take_line "${stat_fd}" stat || true
  stop_followers
  close_fifos
  open_fifos
  write_stopped
  sleep 1
done
