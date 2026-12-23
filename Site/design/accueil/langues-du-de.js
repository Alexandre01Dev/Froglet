// La meme petite langue dans chaque langue du site : .work/accueil5/syntaxe, verifiee avec frog
export const DE = {
 "ar": {
  "project.pad": "project chest {\n    include std\n    languages { prizes = \"prizes.fgram\" }\n}\n",
  "prizes.fgram": "language prizes { forms = module  start = Chest }\ntokens {\n    skip space = /[ \\t\\r\\n]+/\n    keywords \"إذا ظهر\" \"تربح\" \"وإلا تربح\"\n    token NUMBER = /[0-9]+/\n    token WORD = /[ءآأؤإئابةتثجحخدذرزسشصضطظعغفقكلمنهوىيًّ]+/\n}\nrules {\n    Face = \"إذا ظهر\" number:NUMBER \"تربح\" prize:Prize\n    Prize = words:WORD+\n    Chest = faces:Face+ \"وإلا تربح\" other:Prize EOF\n}\nlower {\n    Face = \"\"\"{number} => \"{prize}\" \"\"\"\n    Prize = \"\"\"{each words sep \" \"}\"\"\"\n    Chest = \"\"\"export fun open(dice: Int): String { return match (dice) { {each faces sep \"\\n\"}\n        _ => \"{other}\" } }\"\"\"\n}\n",
  "chest.prizes": "إذا ظهر 6 تربح تاجًا\nإذا ظهر 5 تربح ياقوتة\nإذا ظهر 4 تربح ياقوتة\nوإلا تربح ذبابة\n",
  "main.flet": "include \"chest.prizes\" as chest;\n\nconst dice = 6;\n\nprint(chest.open(dice));\n"
 },
 "de": {
  "project.pad": "project chest {\n    include std\n    languages { prizes = \"prizes.fgram\" }\n}\n",
  "prizes.fgram": "language prizes { forms = module  start = Chest }\ntokens {\n    skip space = /[ \\t\\r\\n]+/\n    keywords \"bei\" \"gewinnst du\" \"sonst\"\n    token NUMBER = /[0-9]+/\n    token WORD = /[a-zA-ZäöüßÄÖÜ]+/\n}\nrules {\n    Face = \"bei\" number:NUMBER \"gewinnst du\" prize:Prize\n    Prize = words:WORD+\n    Chest = faces:Face+ \"sonst\" other:Prize EOF\n}\nlower {\n    Face = \"\"\"{number} => \"{prize}\" \"\"\"\n    Prize = \"\"\"{each words sep \" \"}\"\"\"\n    Chest = \"\"\"export fun open(dice: Int): String { return match (dice) { {each faces sep \"\\n\"}\n        _ => \"{other}\" } }\"\"\"\n}\n",
  "chest.prizes": "bei 6 gewinnst du eine Krone\nbei 5 gewinnst du einen Rubin\nbei 4 gewinnst du einen Rubin\nsonst eine Fliege\n",
  "main.flet": "include \"chest.prizes\" as chest;\n\nconst dice = 6;\n\nprint(chest.open(dice));\n"
 },
 "en": {
  "project.pad": "project chest {\n    include std\n    languages { prizes = \"prizes.fgram\" }\n}\n",
  "prizes.fgram": "language prizes { forms = module  start = Chest }\ntokens {\n    skip space = /[ \\t\\r\\n]+/\n    keywords \"wins\" \"anything else wins\"\n    token NUMBER = /[0-9]+/\n    token WORD = /[a-zA-Z'’]+/\n}\nrules {\n    Face = number:NUMBER \"wins\" prize:Prize\n    Prize = words:WORD+\n    Chest = faces:Face+ \"anything else wins\" other:Prize EOF\n}\nlower {\n    Face = \"\"\"{number} => \"{prize}\" \"\"\"\n    Prize = \"\"\"{each words sep \" \"}\"\"\"\n    Chest = \"\"\"export fun open(dice: Int): String { return match (dice) { {each faces sep \"\\n\"}\n        _ => \"{other}\" } }\"\"\"\n}\n",
  "chest.prizes": "6 wins a crown\n5 wins a ruby\n4 wins a ruby\nanything else wins a fly\n",
  "main.flet": "include \"chest.prizes\" as chest;\n\nconst dice = 6;\n\nprint(chest.open(dice));\n"
 },
 "es": {
  "project.pad": "project chest {\n    include std\n    languages { prizes = \"prizes.fgram\" }\n}\n",
  "prizes.fgram": "language prizes { forms = module  start = Chest }\ntokens {\n    skip space = /[ \\t\\r\\n]+/\n    keywords \"con\" \"ganas\" \"con otro número ganas\"\n    token NUMBER = /[0-9]+/\n    token WORD = /[a-zA-Záéíóúüñ]+/\n}\nrules {\n    Face = \"con\" number:NUMBER \"ganas\" prize:Prize\n    Prize = words:WORD+\n    Chest = faces:Face+ \"con otro número ganas\" other:Prize EOF\n}\nlower {\n    Face = \"\"\"{number} => \"{prize}\" \"\"\"\n    Prize = \"\"\"{each words sep \" \"}\"\"\"\n    Chest = \"\"\"export fun open(dice: Int): String { return match (dice) { {each faces sep \"\\n\"}\n        _ => \"{other}\" } }\"\"\"\n}\n",
  "chest.prizes": "con 6 ganas una corona\ncon 5 ganas un rubí\ncon 4 ganas un rubí\ncon otro número ganas una mosca\n",
  "main.flet": "include \"chest.prizes\" as chest;\n\nconst dice = 6;\n\nprint(chest.open(dice));\n"
 },
 "fr": {
  "project.pad": "project chest {\n    include std\n    languages { prizes = \"prizes.fgram\" }\n}\n",
  "prizes.fgram": "language prizes { forms = module  start = Chest }\ntokens {\n    skip space = /[ \\t\\r\\n]+/\n    keywords \"avec\" \"on gagne\" \"sinon\"\n    token NUMBER = /[0-9]+/\n    token WORD = /[a-zA-Zàâçéèêëîïôùûüœ'’]+/\n}\nrules {\n    Face = \"avec\" number:NUMBER \"on gagne\" prize:Prize\n    Prize = words:WORD+\n    Chest = faces:Face+ \"sinon\" other:Prize EOF\n}\nlower {\n    Face = \"\"\"{number} => \"{prize}\" \"\"\"\n    Prize = \"\"\"{each words sep \" \"}\"\"\"\n    Chest = \"\"\"export fun open(dice: Int): String { return match (dice) { {each faces sep \"\\n\"}\n        _ => \"{other}\" } }\"\"\"\n}\n",
  "chest.prizes": "avec 6 on gagne une couronne\navec 5 on gagne un rubis\navec 4 on gagne un rubis\nsinon une mouche\n",
  "main.flet": "include \"chest.prizes\" as chest;\n\nconst dice = 6;\n\nprint(chest.open(dice));\n"
 },
 "ja": {
  "project.pad": "project chest {\n    include std\n    languages { prizes = \"prizes.fgram\" }\n}\n",
  "prizes.fgram": "language prizes { forms = module  start = Chest }\ntokens {\n    skip space = /[ \\t\\r\\n]+/\n    keywords \"が出たら\" \"それ以外は\"\n    keywords \"王冠\" \"ルビー\" \"ハエ\" \"星\" \"花\" \"ケーキ\"\n    token NUMBER = /[0-9]+/\n}\nrules {\n    Face = number:NUMBER \"が出たら\" prize:Prize\n    Prize = \"王冠\" / \"ルビー\" / \"ハエ\" / \"星\" / \"花\" / \"ケーキ\"\n    Chest = faces:Face+ \"それ以外は\" other:Prize EOF\n}\nlower {\n    Face = \"\"\"{number} => \"{prize}\" \"\"\"\n    Chest = \"\"\"export fun open(dice: Int): String { return match (dice) { {each faces sep \"\\n\"}\n        _ => \"{other}\" } }\"\"\"\n}\n",
  "chest.prizes": "6が出たら王冠\n5が出たらルビー\n4が出たらルビー\nそれ以外はハエ\n",
  "main.flet": "include \"chest.prizes\" as chest;\n\nconst dice = 6;\n\nprint(chest.open(dice));\n"
 },
 "ko": {
  "project.pad": "project chest {\n    include std\n    languages { prizes = \"prizes.fgram\" }\n}\n",
  "prizes.fgram": "language prizes { forms = module  start = Chest }\ntokens {\n    skip space = /[ \\t\\r\\n]+/\n    keywords \"이면\" \"아니면\"\n    keywords \"왕관\" \"루비\" \"파리 한 마리\" \"별\" \"꽃\" \"케이크\"\n    token NUMBER = /[0-9]+/\n}\nrules {\n    Face = number:NUMBER \"이면\" prize:Prize\n    Prize = \"왕관\" / \"루비\" / \"파리 한 마리\" / \"별\" / \"꽃\" / \"케이크\"\n    Chest = faces:Face+ \"아니면\" other:Prize EOF\n}\nlower {\n    Face = \"\"\"{number} => \"{prize}\" \"\"\"\n    Chest = \"\"\"export fun open(dice: Int): String { return match (dice) { {each faces sep \"\\n\"}\n        _ => \"{other}\" } }\"\"\"\n}\n",
  "chest.prizes": "6이면 왕관\n5이면 루비\n4이면 루비\n아니면 파리 한 마리\n",
  "main.flet": "include \"chest.prizes\" as chest;\n\nconst dice = 6;\n\nprint(chest.open(dice));\n"
 },
 "pt-BR": {
  "project.pad": "project chest {\n    include std\n    languages { prizes = \"prizes.fgram\" }\n}\n",
  "prizes.fgram": "language prizes { forms = module  start = Chest }\ntokens {\n    skip space = /[ \\t\\r\\n]+/\n    keywords \"com\" \"você ganha\" \"senão você ganha\"\n    token NUMBER = /[0-9]+/\n    token WORD = /[a-zA-Záàâãçéêíóôõú'’]+/\n}\nrules {\n    Face = \"com\" number:NUMBER \"você ganha\" prize:Prize\n    Prize = words:WORD+\n    Chest = faces:Face+ \"senão você ganha\" other:Prize EOF\n}\nlower {\n    Face = \"\"\"{number} => \"{prize}\" \"\"\"\n    Prize = \"\"\"{each words sep \" \"}\"\"\"\n    Chest = \"\"\"export fun open(dice: Int): String { return match (dice) { {each faces sep \"\\n\"}\n        _ => \"{other}\" } }\"\"\"\n}\n",
  "chest.prizes": "com 6 você ganha uma coroa\ncom 5 você ganha um rubi\ncom 4 você ganha um rubi\nsenão você ganha uma mosca\n",
  "main.flet": "include \"chest.prizes\" as chest;\n\nconst dice = 6;\n\nprint(chest.open(dice));\n"
 },
 "ru": {
  "project.pad": "project chest {\n    include std\n    languages { prizes = \"prizes.fgram\" }\n}\n",
  "prizes.fgram": "language prizes { forms = module  start = Chest }\ntokens {\n    skip space = /[ \\t\\r\\n]+/\n    keywords \"за\" \"дают\" \"за остальное дают\"\n    token NUMBER = /[0-9]+/\n    token WORD = /[абвгдеёжзийклмнопрстуфхцчшщъыьэюяАБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯ]+/\n}\nrules {\n    Face = \"за\" number:NUMBER \"дают\" prize:Prize\n    Prize = words:WORD+\n    Chest = faces:Face+ \"за остальное дают\" other:Prize EOF\n}\nlower {\n    Face = \"\"\"{number} => \"{prize}\" \"\"\"\n    Prize = \"\"\"{each words sep \" \"}\"\"\"\n    Chest = \"\"\"export fun open(dice: Int): String { return match (dice) { {each faces sep \"\\n\"}\n        _ => \"{other}\" } }\"\"\"\n}\n",
  "chest.prizes": "за 6 дают корону\nза 5 дают рубин\nза 4 дают рубин\nза остальное дают муху\n",
  "main.flet": "include \"chest.prizes\" as chest;\n\nconst dice = 6;\n\nprint(chest.open(dice));\n"
 },
 "zh-Hans": {
  "project.pad": "project chest {\n    include std\n    languages { prizes = \"prizes.fgram\" }\n}\n",
  "prizes.fgram": "language prizes { forms = module  start = Chest }\ntokens {\n    skip space = /[ \\t\\r\\n]+/\n    keywords \"掷出\" \"赢得\" \"其他点数赢得\"\n    keywords \"一顶王冠\" \"一颗红宝石\" \"一只苍蝇\" \"一颗星星\" \"一朵花\" \"一块蛋糕\"\n    token NUMBER = /[0-9]+/\n}\nrules {\n    Face = \"掷出\" number:NUMBER \"赢得\" prize:Prize\n    Prize = \"一顶王冠\" / \"一颗红宝石\" / \"一只苍蝇\" / \"一颗星星\" / \"一朵花\" / \"一块蛋糕\"\n    Chest = faces:Face+ \"其他点数赢得\" other:Prize EOF\n}\nlower {\n    Face = \"\"\"{number} => \"{prize}\" \"\"\"\n    Chest = \"\"\"export fun open(dice: Int): String { return match (dice) { {each faces sep \"\\n\"}\n        _ => \"{other}\" } }\"\"\"\n}\n",
  "chest.prizes": "掷出 6 赢得一顶王冠\n掷出 5 赢得一颗红宝石\n掷出 4 赢得一颗红宝石\n其他点数赢得一只苍蝇\n",
  "main.flet": "include \"chest.prizes\" as chest;\n\nconst dice = 6;\n\nprint(chest.open(dice));\n"
 }
}
