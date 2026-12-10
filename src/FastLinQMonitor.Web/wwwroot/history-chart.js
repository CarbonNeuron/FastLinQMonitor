const charts = new WeakMap();

export function draw(canvas, series, from, to) {
    let chart = charts.get(canvas);
    if (!chart) {
        chart = { observer: new ResizeObserver(() => paint(canvas, charts.get(canvas))) };
        charts.set(canvas, chart);
        chart.observer.observe(canvas);
    }
    Object.assign(chart, { series, from, to });
    paint(canvas, chart);
}

export function dispose(canvas) {
    charts.get(canvas)?.observer.disconnect();
    charts.delete(canvas);
}

function paint(canvas, chart) {
    if (!chart?.series) return;
    const width = canvas.clientWidth;
    const height = canvas.clientHeight;
    if (!width || !height) return;
    const scale = window.devicePixelRatio || 1;
    canvas.width = width * scale;
    canvas.height = height * scale;
    const ctx = canvas.getContext("2d");
    ctx.scale(scale, scale);
    ctx.font = "11px system-ui";

    const values = chart.series.flatMap(s => s.points.filter(p => p.time >= chart.from && p.value !== null).map(p => p.value));
    if (!values.length) {
        ctx.fillStyle = "#9aaebf";
        ctx.textAlign = "center";
        ctx.fillText("Waiting for consecutive samples", width / 2, height / 2);
        return;
    }

    const maximum = Math.max(...values, 0.001);
    const stepSize = 10 ** Math.floor(Math.log10(maximum));
    const ceiling = Math.ceil(maximum / stepSize) * stepSize;
    const left = 52, right = width - 14, top = 12, bottom = height - 26;
    const x = time => left + (time - chart.from) / Math.max(1, chart.to - chart.from) * (right - left);
    const y = value => bottom - value / ceiling * (bottom - top);

    ctx.strokeStyle = "#273a4d";
    ctx.fillStyle = "#9aaebf";
    const format = new Intl.NumberFormat(undefined, { notation: "compact", maximumSignificantDigits: 3 });
    for (let i = 0; i <= 4; i++) {
        const value = ceiling * i / 4;
        ctx.beginPath();
        ctx.moveTo(left, y(value));
        ctx.lineTo(right, y(value));
        ctx.stroke();
        ctx.textAlign = "right";
        ctx.fillText(format.format(value), left - 7, y(value) + 4);
    }

    const timeFormat = new Intl.DateTimeFormat(undefined, { hour: "2-digit", minute: "2-digit" });
    for (let i = 0; i <= 2; i++) {
        const time = chart.from + (chart.to - chart.from) * i / 2;
        ctx.textAlign = ["left", "center", "right"][i];
        ctx.fillText(timeFormat.format(new Date(time)), x(time), height - 7);
    }

    ctx.save();
    ctx.beginPath();
    ctx.rect(left, top - 3, right - left, bottom - top + 6);
    ctx.clip();
    for (const series of chart.series) {
        ctx.strokeStyle = series.color;
        ctx.fillStyle = series.color;
        ctx.lineWidth = 2;
        ctx.beginPath();
        let previous = null;
        let count = 0;
        for (const point of series.points) {
            if (point.value === null) {
                previous = null;
                continue;
            }
            const px = x(point.time), py = y(point.value);
            if (previous === null || point.time - previous > 60_000) ctx.moveTo(px, py);
            else ctx.lineTo(px, py);
            previous = point.time;
            count++;
        }
        ctx.stroke();
        if (count === 1) {
            const point = series.points.find(p => p.value !== null);
            ctx.fillRect(x(point.time) - 2, y(point.value) - 2, 4, 4);
        }
    }
    ctx.restore();
}
