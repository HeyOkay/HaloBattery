"""Pure localized model for the transient battery-day card.

Forecasts explicitly assume continuous use; the rate estimator itself measures
active use, never elapsed calendar time. Missing/untrusted input suppresses it.
"""
from datetime import datetime
import math

from halo import i18n
from providers.base import is_coarse_reading


def _finite(value):
    return type(value) in (int, float) and abs(value) <= 1e308 and math.isfinite(value)


def build_model(st, name, day_snapshot, seconds_left, language, light):
    def tr(key, **params):
        return i18n.translate('day.' + key, language=language, **params)
    level = st.level if type(st.level) is int and 0 <= st.level <= 100 else None
    coarse = is_coarse_reading(st)
    stale = (st.online is not True or st.asleep or st.polling_stale or st.polling_paused)
    trusted = level is not None and not stale and not st.approx and not coarse
    if st.approx and not coarse:
        level = None  # a remembered/derived level is not a measured percentage
    if stale:
        status = tr('offline')
    elif st.full and st.charging_known:
        status = tr('full')
    elif not st.charging_known:
        status = tr('power_unknown')
    elif st.charging:
        status = tr('charging')
    else:
        status = tr('on_battery')
    eligible = trusted and st.charging_known is True and not st.charging and not st.full
    valid_estimate = eligible and _finite(seconds_left) and seconds_left >= 0
    if valid_estimate:
        remaining = (i18n.format_left(0, language=language) if level == 0 else
                     tr('remaining_less_hour') if seconds_left < 3600 else
                     tr('remaining_hours', hours=round(seconds_left / 3600)))
    else:
        remaining = '' if (st.charging or st.full) and not stale else tr('not_enough_data')
    now = day_snapshot.get('now')
    try:
        current = datetime.fromtimestamp(now) if _finite(now) else None
    except (OSError, OverflowError, ValueError):
        current = None
    progress = ((current.hour * 3600 + current.minute * 60 + current.second) / 86400
                if current is not None else 0)
    source_bins = day_snapshot.get('bins', [])
    bins = [dict(cell) for cell in source_bins] if (isinstance(source_bins, list)
            and len(source_bins) == 48 and all(isinstance(cell, dict) for cell in source_bins)) else [dict(level=None) for _ in range(48)]
    had_history = any(cell.get('observed') and cell.get('level') is not None for cell in bins)
    body = tr('info_body')
    start, end = day_snapshot.get('start'), day_snapshot.get('end')
    normal_day = _finite(start) and _finite(end) and end - start == 86400
    forecasted = False
    forecast_end = forecast_end_level = None
    if valid_estimate and seconds_left > 0 and normal_day and current is not None and had_history:
        for index, cell in enumerate(bins):
            boundary = start + index * 1800
            if boundary <= now or cell.get('observed') or cell.get('level') is not None:
                continue
            elapsed = boundary + 900 - now
            estimate = level * max(0.0, 1.0 - min(elapsed / seconds_left, 1.0))
            if estimate > 0:
                cell.update(level=estimate, forecast=True, charging=False)
                forecasted = True
    if forecasted:
        body += '\n\n' + tr('continuous_use')
        # A continuous projection is an area with one sloping boundary, not a
        # second series of observed bars. Both endpoints retain the explicit
        # continuous-use assumption above.
        until = min(end, now + seconds_left)
        forecast_end = (until - start) / 86400
        forecast_end_level = level * max(0.0, 1.0 - (until - now) / seconds_left)
    return dict(key=st.key, name=name, kind=st.kind, level=level,
                approximate=coarse, approx=coarse, remaining=remaining, status=status,
                today=tr('today'), time=current.strftime('%H:%M') if current else '',
                legend=[tr('battery_level'), tr('charging'), tr('estimate')],
                info_title=tr('info_title'), info_body=body, no_history=tr('no_history'),
                light=bool(light), bins=bins, progress=progress, font_family='Google Sans',
                forecast_end=forecast_end, forecast_end_level=forecast_end_level)
