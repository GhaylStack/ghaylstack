from pathlib import Path
import json
ROOT=Path(__file__).resolve().parent
WORK=ROOT.parents[1]/'ud'
binding=json.loads((ROOT/'binding.json').read_text(encoding='utf-8-sig'))
CANDIDATE=Path(binding['checkout']).resolve()
REVS={'old':'c8b4c31e7d06aa97d5cd678dcf9ffc72e8ff6918','followup':binding['revision']}
