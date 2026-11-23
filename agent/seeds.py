"""Original summaries of local APIbridge evidence, not copies of BWIKI or guide prose."""
from __future__ import annotations

from hashlib import sha256

from .knowledge import ROOT

# Local fallback is explicit and supplementary; prices/conditions never promoted to live data.
SEEDS = (
    ('净水器', '使用', '原版生产需核对净水器水容器、供电和模组槽。装入后核对真实处理及产出；不能用攻略推断当前电量。', 'docs/api/PRODUCTION-API.zh-CN.md'),
    ('净水器', '获取途径待核实', '机器目录能识别净水器，但不证明当前能购买，也不提供当前报价。先查原版可见库存、授权与报价。', 'docs/validation/S7-CAPABILITIES.zh-CN.md'),
    ('自动售水机', '核心与升级', '在已实测范围，金属锭或普通电子元件作用于原版自动售水机核心可升级。每次仍须查原版准入与成本。', 'docs/api/AUTOMATION-API.zh-CN.md'),
    ('自动售水机', '收入与收款', '实际售价由游戏决定。售水机机内余额和钱包是两项，只有已核实收款才算钱包到账。是否能解锁及售出须另查。', 'docs/api/AUTOMATION-API.zh-CN.md'),
    ('水质扫描仪', '检测', '真实水质读数来自对当前容器使用实际扫描工具和查看原版面板；仅看到容器标签不等于已经检测。', 'docs/api/TOOLS-API.zh-CN.md'),
    ('水路', '原水与设备来源', '已解锁原版水龙头后，可对可达的自有容器补水；排水口一次倒空。接水条件、实际水样与容量以原版为准。', 'docs/api/TOOLS-API.zh-CN.md'),
    ('能量电池', '供电', '原版设备需要对应供电，店内电网和单机电池不能互相替代。核对原版槽位、电池量和日结后的实际变化。', 'docs/api/PRODUCTION-API.zh-CN.md'),
    ('展示柜', '商品吸引买家', '展示柜上架可影响原版顾客吸引；看到吸引力、队列或报价不等于交易完成。未知物品属性不用于估价。', 'docs/api/TRADING-API.zh-CN.md'),
    ('交易规则', '报价与成交', '普通买卖以已可见的原版待确认报价为准，核对顾客、物品和现金。报价变化不能沿用旧值，实际成交后核对余额。', 'docs/api/TRADING-API.zh-CN.md'),
    ('房租', '租金与预留', '正常周租与按揭分别记账。预算以当前日历或钱包观察的金额为准，不照抄历史样本的租金。', 'docs/RENT-LEDGER-VALIDATION-20261120.zh-CN.md'),
    ('新游戏', '开局与特性', '原版主菜单按当前版本公布开局、难度及起始特性；只选可用项目，并遵守点数预算与互斥条件。', 'docs/api/START-STORAGE-API.zh-CN.md'),
    ('人脉', '派系与解锁', '人脉实际可见前置包含原版权益和当前报价；声望或攻略里的人物资料不证明已解锁。', 'docs/api/NETWORK-API.zh-CN.md'),
    ('库存', '原版排序', '只有原版允许整理且对用户开放的库存页才能排序；这不是跨仓或自动卖货。', 'docs/api/START-STORAGE-API.zh-CN.md'),
)


def native_chunks() -> list[dict]:
    result = []
    for page, section, text, path in SEEDS:
        source = ROOT / path
        result.append({'chunk_id': sha256(f'native:{page}:{section}'.encode()).hexdigest()[:24],
            'corpus': 'facts', 'site': 'native_manual', 'page': page, 'title': page, 'section': section,
            'source_url': source.as_uri(), 'fetched_at': '2026-11-20', 'page_hash': sha256(source.read_bytes()).hexdigest(),
            'content_hash': sha256(text.encode()).hexdigest(), 'revision': None, 'game_version': '100-REV13',
            'license': None, 'text': text})
    return result
