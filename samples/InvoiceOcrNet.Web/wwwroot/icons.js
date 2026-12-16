const paths = {
  scan: "M3 8V5Q3 3 5 3H8 M16 3H19Q21 3 21 5V8 M21 16V19Q21 21 19 21H16 M8 21H5Q3 21 3 19V16 M3 12H21 M8 8H16 M8 16H13",
  code: "M7 7L2 12L7 17 M17 7L22 12L17 17 M14 4L10 20",
  external: "M14 4H20V10 M20 4L10 14 M10 5H5Q4 5 4 6V19Q4 20 5 20H18Q19 20 19 19V14",
  upload: "M12 15V3 M7 8L12 3L17 8 M4 14V19Q4 21 6 21H18Q20 21 20 19V14",
  download: "M12 3V15 M7 10L12 15L17 10 M4 15V19Q4 21 6 21H18Q20 21 20 19V15",
  file: "M6 2H14L20 8V20Q20 22 18 22H6Q4 22 4 20V4Q4 2 6 2Z M14 2V8H20 M8 12H16 M8 16H14",
  down: "M6 9L12 15L18 9",
  plus: "M5 12H19 M12 5V19",
  minus: "M5 12H19",
  fit: "M3 8V4H8 M16 4H21V8 M21 16V20H16 M8 20H3V16 M7 9H17V15H7Z",
  expand: "M14 3H21V10 M21 3L14 10 M10 21H3V14 M3 21L10 14",
  close: "M6 6L18 18 M18 6L6 18",
  undo: "M9 4L4 9L9 14 M4 9H15A5 5 0 0 1 15 19H9",
  warn: "M10.3 4Q12 1 13.7 4L22 18Q23 21 20 21H4Q1 21 2 18Z M12 9V13 M12 17V17.2",
  edit: "M4 16L16 4Q17 3 18 4L20 6Q21 7 20 8L8 20L3 21Z M14 6L18 10"
};

export function icon(element, name) {
  element.dataset.icon = name;
  element.setAttribute("aria-hidden", "true");
  element.innerHTML = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="' + paths[name] + '"/></svg>';
}

document.querySelectorAll("[data-icon]").forEach(el => icon(el, el.dataset.icon));
