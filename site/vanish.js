// A photo of a messy room, live: point at a thing for its outline, click and it goes as dust. The outlines
// and what was behind each thing were found and painted by the app itself.
import { $, el, place, still } from "./shelf.js";
import { boxOf, sleep } from "./flight.js";
import { once } from "./page.js";

const WIDE = 1536, HIGH = 1024; // The photo's own pixels, which everything here is measured in.
const things = [
  { name: "sock", label: "the sock", at: [14, 282, 188, 235], outline: "M92 334Q100 333 107 333Q114 334 118 334Q121 335 123 337Q126 338 126 339Q127 341 126 342Q125 343 121 346Q117 349 115 351Q113 353 112 357Q110 360 109 363Q109 366 109 376Q109 387 110 391Q110 395 112 400Q114 405 114 409Q114 412 110 420Q107 428 105 433Q102 438 100 440Q98 442 96 444Q94 446 90 447Q86 449 82 448Q78 448 75 447Q73 446 72 445Q70 444 68 440Q66 436 66 432Q65 429 65 420Q65 411 66 406Q66 401 66 384Q65 366 66 362Q66 359 67 357Q67 355 70 350Q73 344 75 342Q77 340 80 338Q83 336 92 334Z" },
  { name: "pizza", label: "the pizza", at: [146, 346, 376, 268], outline: "M306 384Q307 383 323 383Q339 383 352 385Q365 387 376 387Q387 387 396 389Q406 390 418 391Q430 391 432 392Q435 393 437 394Q438 396 440 397Q441 399 442 401Q443 403 443 406Q443 409 441 415Q439 420 439 428Q439 437 436 444Q433 451 433 460Q433 470 430 477Q427 484 426 499Q426 514 424 517Q423 520 418 527Q413 533 401 547Q388 561 384 563Q380 565 375 565Q371 565 368 565Q365 564 354 563Q344 561 334 561Q324 561 310 559Q297 557 288 557Q280 557 270 555Q260 554 249 553Q237 553 234 552Q232 550 230 548Q228 545 228 542Q227 540 227 538Q227 535 228 533Q229 530 230 528Q232 527 243 517Q254 508 265 500Q276 493 278 491Q280 489 280 485Q281 482 281 473Q282 465 284 457Q287 450 287 442Q287 434 290 427Q293 420 293 411Q294 402 298 394Q301 387 303 386Q304 384 306 384ZM313 508Q307 508 300 509Q293 510 289 510Q285 511 282 512Q280 514 279 515Q278 516 278 518Q278 519 279 520Q280 521 290 526Q301 532 305 533Q309 535 311 535Q313 534 315 534Q316 533 318 531Q320 529 323 522Q327 516 327 514Q327 512 326 510Q324 509 322 508Q319 508 313 508ZM360 510Q359 511 357 512Q355 513 352 517Q350 521 348 524Q347 527 348 530Q349 532 350 533Q351 533 353 534Q355 534 366 532Q377 529 384 528Q390 526 391 524Q392 523 392 521Q391 519 387 518Q384 516 375 513Q366 511 364 510Q362 510 360 510Z" },
  { name: "balloon", label: "the balloon", at: [98, 702, 320, 312], outline: "M187 743Q197 739 208 740Q218 740 226 741Q234 743 241 746Q247 749 254 752Q260 755 266 760Q272 765 277 769Q281 774 287 782Q294 789 296 793Q299 797 302 803Q305 810 308 816Q311 821 312 827Q314 833 316 838Q318 842 319 852Q320 862 320 864Q321 866 324 868Q327 871 328 872Q329 873 329 875Q330 877 329 878Q329 879 328 880Q327 881 325 882Q323 882 319 880Q315 878 312 878Q310 878 300 883Q290 887 279 890Q268 893 259 895Q249 896 238 897Q227 897 224 897Q222 896 210 894Q199 891 192 888Q185 885 175 879Q165 873 163 871Q161 870 156 864Q151 858 148 853Q145 848 141 841Q138 833 136 822Q133 812 134 809Q134 806 136 795Q138 785 139 783Q140 781 144 774Q149 767 156 760Q163 753 170 749Q177 746 187 743Z" },
  { name: "cup", label: "the cup", at: [698, 731, 348, 227], outline: "M806 804Q809 803 813 803Q817 803 822 805Q828 807 834 807Q840 808 846 809Q852 811 858 811Q865 811 874 814Q883 816 886 818Q889 819 891 822Q893 825 894 828Q895 831 895 838Q895 845 894 848Q893 851 891 854Q889 857 886 858Q883 860 880 862Q877 863 871 864Q866 865 862 865Q858 865 852 867Q846 868 841 869Q836 869 825 873Q813 876 810 875Q806 875 804 872Q801 870 797 864Q793 859 792 856Q791 853 791 838Q791 823 792 820Q793 817 796 813Q799 808 801 807Q803 805 806 804Z" },
  { name: "goose", label: "Gerald", at: [594, 190, 212, 419], outline: "M668 229Q672 227 678 227Q683 227 686 229Q690 230 694 234Q698 238 700 242Q702 246 702 250Q703 253 703 262Q703 272 702 276Q702 280 700 287Q697 293 697 312Q697 331 698 335Q698 339 701 343Q703 347 707 351Q711 355 719 360Q727 364 733 369Q739 374 741 374Q743 375 746 376Q748 376 755 376Q762 376 764 377Q767 378 767 381Q768 383 768 386Q768 388 766 392Q764 397 763 402Q762 407 758 416Q755 426 751 432Q747 438 740 445Q733 451 730 456Q727 461 726 462Q726 464 726 467Q727 469 728 472Q729 474 731 477Q734 480 734 482Q735 483 734 484Q734 486 732 487Q730 488 724 489Q718 490 713 490Q708 490 705 488Q701 487 696 486Q692 485 682 487Q672 488 668 487Q664 487 662 486Q660 486 659 485Q658 484 658 482Q658 480 658 479Q659 477 664 475Q669 472 671 470Q672 468 673 466Q674 464 674 462Q674 460 673 456Q671 453 665 447Q659 440 654 435Q650 429 647 420Q643 412 642 409Q641 406 641 399Q641 392 642 388Q642 385 644 380Q646 375 647 371Q648 367 650 362Q652 357 653 351Q654 345 656 338Q659 332 659 326Q660 320 662 314Q665 308 665 295Q666 282 665 278Q665 274 664 273Q663 272 661 270Q659 268 656 267Q653 265 646 265Q639 265 638 264Q636 263 634 262Q632 260 632 258Q632 257 633 255Q635 253 643 248Q651 244 658 238Q664 231 668 229ZM699 457Q697 457 696 458Q695 459 693 460Q692 461 692 464Q691 466 691 469Q692 471 693 474Q694 476 695 477Q697 478 699 478Q701 479 702 478Q704 477 707 473Q711 470 711 468Q712 467 712 465Q711 463 711 461Q710 460 708 459Q706 458 704 457Q701 457 699 457Z" },
  { name: "cone", label: "the traffic cone", at: [874, 371, 320, 479], outline: "M1021 449Q1024 447 1028 448Q1032 448 1034 449Q1037 450 1040 458Q1043 465 1044 468Q1044 472 1045 480Q1045 489 1048 497Q1050 506 1051 513Q1051 521 1054 530Q1056 539 1057 550Q1057 561 1060 567Q1062 574 1063 583Q1063 593 1066 601Q1068 610 1069 617Q1069 625 1070 629Q1070 634 1073 641Q1076 648 1077 650Q1079 651 1083 654Q1088 656 1090 658Q1092 660 1094 671Q1097 682 1097 684Q1096 686 1096 688Q1095 690 1093 691Q1092 692 1089 693Q1085 693 1080 694Q1074 694 1069 694Q1064 693 1048 693Q1033 693 1002 693Q971 692 968 692Q965 691 964 690Q962 689 961 686Q960 684 959 682Q959 679 959 672Q959 665 960 661Q960 657 961 656Q962 654 964 653Q965 652 970 650Q976 649 978 646Q979 643 981 640Q982 637 983 625Q984 614 986 607Q988 600 989 591Q990 583 992 574Q995 566 995 558Q996 550 998 541Q1001 532 1001 525Q1002 518 1004 509Q1007 500 1007 490Q1008 481 1010 476Q1012 470 1013 464Q1013 458 1014 456Q1015 453 1017 452Q1018 450 1021 449Z" },
  { name: "flamingo", label: "the flamingo", at: [1134, 326, 402, 500], outline: "M1286 368Q1290 368 1293 368Q1295 368 1299 368Q1303 369 1310 372Q1318 374 1323 378Q1328 382 1332 386Q1336 390 1337 394Q1339 397 1341 406Q1344 414 1343 418Q1343 422 1340 431Q1337 440 1337 442Q1338 443 1338 445Q1339 446 1342 446Q1344 447 1353 447Q1362 448 1372 450Q1382 452 1389 454Q1395 457 1401 460Q1407 462 1413 467Q1420 471 1425 475Q1429 479 1433 482Q1436 486 1442 495Q1449 504 1453 514Q1458 523 1461 535Q1464 547 1465 563Q1465 580 1464 584Q1464 588 1461 598Q1457 607 1454 614Q1451 620 1448 625Q1446 630 1442 634Q1438 639 1433 645Q1428 650 1418 657Q1408 665 1399 668Q1391 672 1383 674Q1375 677 1364 678Q1354 679 1348 679Q1341 679 1328 677Q1314 676 1306 673Q1298 670 1291 668Q1284 665 1279 661Q1274 658 1268 653Q1262 648 1256 642Q1250 636 1246 629Q1241 623 1236 611Q1230 600 1227 588Q1225 576 1224 570Q1223 564 1224 558Q1224 551 1226 546Q1228 540 1229 534Q1230 528 1234 519Q1238 511 1240 506Q1243 501 1249 493Q1255 486 1258 479Q1262 472 1265 469Q1267 465 1283 449Q1298 433 1299 430Q1301 427 1301 423Q1301 420 1300 418Q1298 416 1296 415Q1293 415 1281 419Q1270 423 1267 425Q1264 427 1259 431Q1255 436 1253 439Q1252 442 1251 444Q1250 446 1249 453Q1248 460 1247 463Q1246 466 1245 467Q1244 469 1242 469Q1240 470 1238 470Q1235 470 1233 468Q1231 466 1229 460Q1226 455 1225 449Q1224 443 1225 438Q1226 434 1229 427Q1231 420 1239 410Q1247 400 1252 392Q1257 384 1259 381Q1262 379 1267 376Q1273 373 1277 371Q1282 369 1286 368ZM1345 513Q1334 513 1330 515Q1325 517 1320 519Q1315 522 1311 526Q1307 530 1303 535Q1299 540 1298 543Q1297 546 1297 552Q1296 557 1296 562Q1296 566 1297 573Q1298 579 1300 583Q1301 587 1304 591Q1307 596 1311 599Q1315 603 1318 605Q1321 606 1325 608Q1329 610 1334 611Q1339 612 1342 613Q1346 613 1352 612Q1357 611 1361 610Q1365 609 1370 607Q1374 605 1378 601Q1383 598 1385 594Q1388 591 1389 588Q1390 586 1393 577Q1397 569 1397 565Q1397 562 1396 558Q1396 554 1393 547Q1390 540 1389 538Q1388 535 1386 532Q1383 530 1379 525Q1374 521 1368 518Q1363 516 1359 515Q1356 513 1345 513Z" },
];

export function startVanish() {
  const section = $("[data-vanish]");
  const room = $("[data-room]", section);
  const photo = $("img", room);
  const says = $("[data-room-says]", section);
  const lines = el("div", "room-lines");
  const dust = el("canvas", "room-dust");
  const svgOf = (name, attributes) => {
    const node = document.createElementNS("http://www.w3.org/2000/svg", name);
    for (const [key, value] of Object.entries(attributes)) node.setAttribute(key, value);
    return node;
  };
  const svg = svgOf("svg", { viewBox: `0 0 ${WIDE} ${HIGH}`, role: "group", "aria-label": "Things in the photo" });
  let touched = false; // By the visitor, who then needs no showing.
  let clouds = [], drawing = false;

  for (const thing of things) {
    const [x, y, w, h] = thing.at;
    thing.gone = false;
    // What was behind it, with its shadow gone.
    thing.behind = place(el("img", "behind"), { left: `${(x / WIDE) * 100}%`, top: `${(y / HIGH) * 100}%`, width: `${(w / WIDE) * 100}%` });
    Object.assign(thing.behind, { alt: "", width: w, height: h });
    room.append(thing.behind);
    const shape = svgOf("path", { d: thing.outline, "fill-rule": "evenodd", role: "button", tabindex: "0", "aria-pressed": "false", "aria-label": `Make ${thing.label} vanish` });
    thing.shape = shape;
    shape.addEventListener("click", (event) => {
      touched = true;
      toggle(thing, event.detail ? pointOf(event) : null);
    });
    shape.addEventListener("keydown", (event) => {
      if (event.key !== "Enter" && event.key !== " ") return;
      event.preventDefault();
      touched = true;
      toggle(thing);
    });
    svg.append(shape);
  }
  lines.append(svg);
  room.append(dust, lines);

  function pointOf(event) {
    const box = boxOf(room);
    return { x: ((event.clientX - box.x) / box.w) * WIDE, y: ((event.clientY - box.y) / box.h) * HIGH };
  }

  async function toggle(thing, from) {
    thing.gone = !thing.gone;
    thing.shape.setAttribute("aria-pressed", String(thing.gone));
    speak();
    clouds = clouds.filter((cloud) => cloud.thing !== thing);
    if (thing.gone) {
      load(thing);
      await thing.behind.decode().catch(() => {});
      if (!thing.gone) return;
      if (!still) scatter(thing, from);
    }
    thing.shape.classList.toggle("gone", thing.gone);
    thing.behind.classList.toggle("shown", thing.gone);
  }

  const load = (thing) => thing.behind.src || (thing.behind.src = `/assets/photos/mess-${thing.name}.webp`);

  /** Sam sees what is left. */
  function speak() {
    const gone = (name) => things.find((thing) => thing.name === name).gone;
    const onShow = things.filter((thing) => thing.name !== "goose" && inSight(thing));
    const words = gone("goose") ? "Put the goose back." : onShow.every((thing) => thing.gone) ? "Since when do you tidy up?" : "";
    if (words) says.textContent = words;
    says.classList.toggle("unsaid", !words);
  }

  /** On a phone the photo is wider than the page. */
  function inSight({ at: [x, , w] }) {
    const box = boxOf(room), middle = box.x + ((x + w / 2) / WIDE) * box.w;
    return middle > 0 && middle < innerWidth;
  }

  /* ---------- Dust ---------- */

  /** Takes the thing apart, from where it was clicked outwards. */
  function scatter(thing, from) {
    const { width, height } = room.getBoundingClientRect();
    const sharp = Math.min(devicePixelRatio || 1, 2), scale = (width * sharp) / WIDE;
    if (dust.width !== Math.round(width * sharp)) Object.assign(dust, { width: Math.round(width * sharp), height: Math.round(height * sharp) });
    const [x, y, w, h] = thing.at.map((side) => Math.round(side * scale));
    const cut = Object.assign(document.createElement("canvas"), { width: w, height: h });
    const pen = cut.getContext("2d", { willReadFrequently: true });
    pen.setTransform(scale, 0, 0, scale, -x, -y);
    pen.clip(new Path2D(thing.outline), "evenodd");
    pen.drawImage(photo, 0, 0, WIDE, HIGH);
    const { data } = pen.getImageData(0, 0, w, h);
    const grain = Math.max(2, Math.round(1.6 * sharp)), grains = [];
    const start = from ? { x: from.x * scale - x, y: from.y * scale - y } : { x: w * 0.3, y: h * 0.6 };
    const reach = Math.hypot(w, h);
    for (let v = 0; v < h; v += grain) {
      for (let u = 0; u < w; u += grain) {
        const at = (Math.min(v + (grain >> 1), h - 1) * w + Math.min(u + (grain >> 1), w - 1)) * 4;
        const edge = data[at + 3] < 128; // Only goes: too little of it to fly.
        const wait = (Math.hypot(u - start.x, v - start.y) / reach) * 620 + Math.random() * 130;
        grains.push({ u, v, wait, life: edge ? 0 : 520 + Math.random() * 620, side: (Math.random() - 0.3) * 90 * sharp, up: (40 + Math.random() * 110) * sharp, sway: Math.random() * 6.3, color: `rgb(${data[at]} ${data[at + 1]} ${data[at + 2]})`, off: false });
      }
    }
    pen.setTransform(1, 0, 0, 1, 0, 0);
    clouds.push({ thing, cut, pen, x, y, grain, grains, sharp, began: performance.now() });
    // The first frame at once, so the thing is never missing before it goes.
    draw(performance.now());
    if (!drawing) requestAnimationFrame(step);
    drawing = true;
  }

  function step(now) {
    draw(now);
    drawing = clouds.length > 0;
    if (drawing) requestAnimationFrame(step);
  }

  function draw(now) {
    const pen = dust.getContext("2d");
    pen.clearRect(0, 0, dust.width, dust.height);
    clouds = clouds.filter((cloud) => {
      const { cut, x, y, grain, grains, sharp } = cloud, since = now - cloud.began;
      for (const one of grains) {
        if (one.off || since < one.wait) continue;
        one.off = true;
        cloud.pen.clearRect(one.u, one.v, grain, grain);
      }
      pen.globalAlpha = 1;
      pen.drawImage(cut, x, y);
      let left = false;
      for (const one of grains) {
        const t = (since - one.wait) / one.life;
        if (t < 1) left = true;
        if (!(t > 0 && t < 1)) continue;
        const far = t * t * (2 - t), size = grain * (1 - t * 0.55);
        pen.globalAlpha = (1 - t) ** 1.4;
        pen.fillStyle = one.color;
        pen.fillRect(x + one.u + one.side * far + Math.sin(one.sway + t * 5) * 5 * sharp * t, y + one.v - one.up * far, size, size);
      }
      return left;
    });
    pen.globalAlpha = 1;
  }

  // It shows once what a click does: the traffic cone goes. Then it is the visitor's.
  once(section, () => things.forEach(load), 0.05);
  once(room, async () => {
    if (still) return;
    await sleep(1100);
    if (touched) return;
    const cone = things.find((thing) => thing.name === "cone");
    cone.shape.classList.add("aimed");
    await sleep(850);
    cone.shape.classList.remove("aimed");
    if (!touched) toggle(cone);
  }, 0.5);
}
