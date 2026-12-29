"""Generate literal search fragments for paired localization dictionaries."""
import re
import unicodedata


# Match concepts in the wish, not necessarily in label order. Each fragment
# must stand on its own: leads() ORs all terms across both languages.
_DOWNLOAD = r'download|下载|下完|边下'
_INTENTS = (
    ((_DOWNLOAD, r'shut[ -]?down|power[ -]?(off|down)|关机|关闭电脑|关闭计算机|'
                 r'(turn|shut) off (the |my )?(pc|computer|system)'),
     'shut down|shutdown|power off|power down|turn off the computer|turn off my pc|'
     'downloads finish|downloads complete|after downloading|关机|关闭计算机|关闭电脑|'
     '下载完成后|下载结束后|下载完毕后|下载后'),
    ((_DOWNLOAD, r'\bplay|\bgam(?:e|ing)|游戏|玩|对局'),
     "while play|while i play|while i'm play|while gaming|during play|during gam|in-game download|"
     'while a game|游戏运行时|游戏时|游戏中|游戏期间|玩游戏|'
     '游玩时|对局中|边玩边下'),
    ((r'minimi[sz]|system tray|最小化|托盘', r'clos|exit|\bx\b|关闭|关窗|退出|点叉'),
     'minimize|minimise|system tray|to tray|on close|when clos|close button|'
     'instead of exit|最小化|系统托盘|到托盘|关闭时|关闭窗口|关闭按钮|点击关闭'),
    ((r'market|promo|advert|\bads?\b|offers?|deals?|sale alerts?|newsletter|'
      r'营销|促销|推广|广告|优惠|特价|折扣|活动推送',),
     'marketing|promoti|advertis|special offer|offer notif|sale notif|sale alert|'
     'deal alert|newsletter|营销|促销|推广|广告|优惠|特价|折扣'),
    ((r'start[ -]?up|auto[ -]?(start|launch|run)|boot|log[ -]?(in|on)|sign[ -]?in|'
      r'(computer|system|pc) starts?|start with|launch with|run with|with the system|'
      r'开机|自启|随系统|自动启动|自动运行|系统启动|登录时|登陆时|登录启动',),
     'startup|start-up|at login|on login|when i log|when i sign|computer start|system start|'
     'on boot|autostart|开机|自启|随系统|登录启动|登录时|自动启动'),
)


def _ngrams(text):
    # Prefer longer runs before narrower overlapping fragments. Keep punctuation
    # literal, and never splice across a removed control character.
    generic = {'the', 'and', 'for', 'with', 'when', 'from', 'this', 'that', 'my', 'to',
               'of', 'on', 'in', 'at', 'an', 'is', 'off', 'turn', 'enable', 'disable',
               'app', 'settings', 'system', 'please', '设置', '开启', '关闭', '自动'}
    runs = [part for part in text.split() if len(part) >= 2 and part not in generic]
    for width in (40, 8, 5, 3, 2):
        for run in runs:
            size = min(width, len(run))
            if size == 2 and len(run) > 2 and run.isascii():
                continue
            for i in range(len(run) - size + 1):
                yield run[i:i + size]


def terms(wish: str) -> list[str]:
    """Return at most sixteen unique, printable substrings, not regexes."""
    text = unicodedata.normalize('NFKC', wish).casefold()
    text = ' '.join(''.join(c if c.isprintable() else ' ' for c in text).split())
    for cues, fragments in _INTENTS:
        if all(re.search(cue, text) for cue in cues):
            return fragments.split('|')

    result = []
    for fragment in _ngrams(text):
        if fragment not in result:
            result.append(fragment)
            if len(result) == 16:
                break
    if not result and len(text) >= 2:
        result.append(text[:40].strip())
    return result or ['未知', 'unknown']
