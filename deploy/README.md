# TestBuilder.MockServer вЂ” СЂР°Р·РІС‘СЂС‚С‹РІР°РЅРёРµ

РЎРµСЂРІРёСЃ РїСЂРёРЅРёРјР°РµС‚ СЂРµРіРёСЃС‚СЂР°С†РёРё СѓРґР°Р»С‘РЅРЅС‹С… РјРѕРєРѕРІ РѕС‚ TestBuilder Рё РѕР±СЃР»СѓР¶РёРІР°РµС‚ РїСѓР±Р»РёС‡РЅС‹Рµ
РІС‹Р·РѕРІС‹ С‡РµСЂРµР· ingress:

```text
https://spb-hubelma-dev.office.lenta.com/testBuilder/m/{mockId}/webhook
```

## РЎРѕСЃС‚Р°РІ

```text
deploy/
  docker/Dockerfile          РѕР±СЂР°Р· MockServer
  kind/kind-config.yaml      РїСЂРёРјРµСЂ Kind СЃ ingress-РїРѕСЂС‚Р°РјРё
  k8s/
    00-namespace.yaml        namespace testbuilder
    10-deployment.yaml       Deployment, 1 СЂРµРїР»РёРєР°
    20-service.yaml          ClusterIP :8080
    30-ingress.yaml          host + /testBuilder + TLS
    kustomization.yaml
    secret.example.yaml      РЅРµРѕР±СЏР·Р°С‚РµР»СЊРЅС‹Р№ SERVICE_TOKEN
```

## 1. Р—Р°РіСЂСѓР·РёС‚СЊ РѕР±СЂР°Р·

Р“РѕС‚РѕРІС‹Р№ Р°СЂС…РёРІ: `TestBuilder.MockServer-1.1.1-docker.tar`. РћРЅ С‚Р°РєР¶Рµ РІС…РѕРґРёС‚ РІ
`TestBuilder.MockServer-1.1.1-k8s-bundle.zip` РІРјРµСЃС‚Рµ СЃ linux-СЃР±РѕСЂРєРѕР№ Рё РєР°С‚Р°Р»РѕРіРѕРј `deploy`.

```powershell
docker load -i .\TestBuilder.MockServer-1.1.1-docker.tar
docker images testbuilder-mockserver
```

### Р•СЃР»Рё РёСЃРїРѕР»СЊР·СѓРµС‚СЃСЏ Kind

```powershell
kind load docker-image testbuilder-mockserver:1.1.1 --name <cluster-name>
```

РёР»Рё:

```powershell
kind load image-archive .\TestBuilder.MockServer-1.1.1-docker.tar --name <cluster-name>
```

Р’ deployment СѓРєР°Р·Р°РЅ РѕР±СЂР°Р· `testbuilder-mockserver:1.1.1` Рё `imagePullPolicy: IfNotPresent`.

### Р•СЃР»Рё РѕР±СЂР°Р· Р·Р°Р»РёРІР°РµС‚СЃСЏ РІ РєРѕСЂРїРѕСЂР°С‚РёРІРЅС‹Р№ registry

```powershell
docker tag testbuilder-mockserver:1.1.1 <registry>/<namespace>/testbuilder-mockserver:1.1.1
docker push <registry>/<namespace>/testbuilder-mockserver:1.1.1
```

Р—Р°РјРµРЅРёС‚Рµ `image:` РІ `deploy/k8s/10-deployment.yaml` РЅР° РЅРѕРІС‹Р№ Р°РґСЂРµСЃ.

## 2. TLS-СЃРµСЂС‚РёС„РёРєР°С‚

РЎРµСЂС‚РёС„РёРєР°С‚ РґР»СЏ `spb-hubelma-dev.office.lenta.com` РєР»Р°РґС‘С‚СЃСЏ РІ secret
`testbuilder-tls` РІ namespace `testbuilder`:

```powershell
kubectl create namespace testbuilder --dry-run=client -o yaml | kubectl apply -f -
kubectl -n testbuilder create secret tls testbuilder-tls `
  --cert=.\certs\spb-hubelma-dev.office.lenta.com.crt `
  --key=.\certs\spb-hubelma-dev.office.lenta.com.key
```

Ingress РёСЃРїРѕР»СЊР·СѓРµС‚ `ingressClassName: nginx`. Р•СЃР»Рё РІ РєР»Р°СЃС‚РµСЂРµ РґСЂСѓРіРѕР№ ingress
controller вЂ” РїРѕРјРµРЅСЏР№С‚Рµ РєР»Р°СЃСЃ Рё, РїСЂРё РЅРµРѕР±С…РѕРґРёРјРѕСЃС‚Рё, annotations.

## 3. РџСЂРёРјРµРЅРёС‚СЊ РјР°РЅРёС„РµСЃС‚С‹

```powershell
kubectl apply -k .\deploy\k8s
kubectl -n testbuilder get pods,svc,ingress
```

РџСЂРѕРІРµСЂРєР°:

```powershell
kubectl -n testbuilder port-forward svc/testbuilder-mockserver 5080:8080
# РІ РґСЂСѓРіРѕРј РѕРєРЅРµ:
curl.exe http://127.0.0.1:5080/testBuilder/healthz
```

Р§РµСЂРµР· ingress:

```text
https://spb-hubelma-dev.office.lenta.com/testBuilder/healthz
```

Р”Р»СЏ Kind СЃ РїСЂРёРјРµСЂРѕРј `deploy/kind/kind-config.yaml` ingress-РїРѕСЂС‚С‹ РїСЂРѕР±СЂРѕС€РµРЅС‹ РєР°Рє
`8080 -> 80` Рё `8443 -> 443`:

```text
http://127.0.0.1:8080/testBuilder/healthz
https://127.0.0.1:8443/testBuilder/healthz   (-k РґР»СЏ self-signed)
```

Р•СЃР»Рё Kind СѓР¶Рµ СЃРѕР·РґР°РЅ, РґРѕР±Р°РІСЊС‚Рµ РїСЂРѕР±СЂРѕСЃ РїРѕСЂС‚РѕРІ РІ РµРіРѕ РєРѕРЅС„РёРі РёР»Рё РёСЃРїРѕР»СЊР·СѓР№С‚Рµ
`kubectl port-forward` / СЃСѓС‰РµСЃС‚РІСѓСЋС‰РёР№ ingress.

## 4. РќР°СЃС‚СЂРѕР№РєРё СЃРµСЂРІРёСЃР°

РџРµСЂРµРјРµРЅРЅС‹Рµ РѕРєСЂСѓР¶РµРЅРёСЏ Deployment:

| РџРµСЂРµРјРµРЅРЅР°СЏ | Р—РЅР°С‡РµРЅРёРµ |
|---|---|
| `ASPNETCORE_URLS` | `http://+:8080` |
| `PATHBASE` | `/testBuilder` |
| `PUBLIC_BASE_URL` | `https://spb-hubelma-dev.office.lenta.com/testBuilder` |
| `SERVICE_TOKEN` | РЅРµРѕР±СЏР·Р°С‚РµР»СЊРЅС‹Р№; РёР· secret `testbuilder-mockserver` |

Ingress **РЅРµ РґРѕР»Р¶РµРЅ РѕР±СЂРµР·Р°С‚СЊ РїСЂРµС„РёРєСЃ** `/testBuilder`: СЃРµСЂРІРёСЃ СЃР°Рј РёСЃРїРѕР»СЊР·СѓРµС‚
`PathBase=/testBuilder`. Р’ `30-ingress.yaml` РїСѓС‚СЊ РїРµСЂРµРґР°С‘С‚СЃСЏ РєР°Рє РµСЃС‚СЊ.

РўРµР»Рѕ Р·Р°РїСЂРѕСЃРѕРІ РЅРµ РѕРіСЂР°РЅРёС‡РёРІР°РµС‚СЃСЏ:

- Kestrel: `MaxRequestBodySize = null`;
- nginx ingress: `proxy-body-size: "0"`.

## 5. РќРµСЃРєРѕР»СЊРєРѕ РІС‹Р·РѕРІРѕРІ Рё TTL

- РЎРѕСЃС‚РѕСЏРЅРёРµ С…СЂР°РЅРёС‚СЃСЏ РІ РїР°РјСЏС‚Рё; Р·Р°РїСѓСЃРєР°Р№С‚Рµ **РѕРґРЅСѓ СЂРµРїР»РёРєСѓ**.
- РЎРµСЃСЃРёСЏ Р¶РёРІС‘С‚ `max(300, TimeoutSeconds + 60)` СЃРµРєСѓРЅРґ.
- РџРѕСЃР»Рµ РґРѕСЃС‚РёР¶РµРЅРёСЏ `expectedRequestCount` РЅРѕРІС‹Рµ РІС‹Р·РѕРІС‹ РґРѕ РёСЃС‚РµС‡РµРЅРёСЏ TTL РІСЃС‘ СЂР°РІРЅРѕ
  РїРѕР»СѓС‡Р°СЋС‚ РЅР°СЃС‚СЂРѕРµРЅРЅС‹Р№ РѕС‚РІРµС‚.
- `expectedRequestCount = 0` вЂ” Р±Р»РѕРє Р¶РґС‘С‚ РґРѕ С‚Р°Р№РјР°СѓС‚Р° Рё СЃРѕР±РёСЂР°РµС‚ РІСЃРµ РїСЂРёС€РµРґС€РёРµ РІС‹Р·РѕРІС‹.
- РџСЂРё СЂРµСЃС‚Р°СЂС‚Рµ pod-Р° Р°РєС‚РёРІРЅС‹Рµ СЃРµСЃСЃРёРё РїСЂРѕРїР°РґР°СЋС‚ вЂ” СЌС‚Рѕ РѕР¶РёРґР°РµРјРѕ РґР»СЏ mock-СЃРµСЂРІРёСЃР°.

## 6. Р”РѕСЃС‚СѓРї Рё С‚РѕРєРµРЅС‹

РЎРµР№С‡Р°СЃ **С‚РѕРєРµРЅ РІС‹Р·С‹РІР°СЋС‰РµР№ СЃРёСЃС‚РµРјС‹ РЅРµ С‚СЂРµР±СѓРµС‚СЃСЏ**: Р»СЋР±РѕР№, РєС‚Рѕ Р·РЅР°РµС‚ URL СЃ `mockId`,
РјРѕР¶РµС‚ РІС‹Р·РІР°С‚СЊ РјРѕРє. `mockId` вЂ” СЃР»СѓС‡Р°Р№РЅС‹Р№ 32-СЃРёРјРІРѕР»СЊРЅС‹Р№ РёРґРµРЅС‚РёС„РёРєР°С‚РѕСЂ.

РћРїС†РёРѕРЅР°Р»СЊРЅРѕ РјРѕР¶РЅРѕ РІРєР»СЋС‡РёС‚СЊ СЃРµСЂРІРёСЃРЅС‹Р№ С‚РѕРєРµРЅ С‚РѕР»СЊРєРѕ РґР»СЏ control API (`/api/*`):

```powershell
[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
kubectl -n testbuilder create secret generic testbuilder-mockserver `
  --from-literal=service-token='<token>'
kubectl -n testbuilder rollout restart deployment/testbuilder-mockserver
```

РџРѕСЃР»Рµ СЌС‚РѕРіРѕ РІ Р±Р»РѕРєРµ В«РџСЂРёРµРј Р·Р°РїСЂРѕСЃР°В» РЅСѓР¶РЅРѕ Р·Р°РїРѕР»РЅРёС‚СЊ В«РўРѕРєРµРЅ СЃРµСЂРІРёСЃР°В». РЎРµСЂРІРёСЃ СЃСЂР°РІРЅРёРІР°РµС‚
РµРіРѕ СЃ `X-Mock-Service-Token` Р·Р° РїРѕСЃС‚РѕСЏРЅРЅРѕРµ РІСЂРµРјСЏ. РџСѓР±Р»РёС‡РЅС‹Р№ `/m/*` endpoint РїСЂРё СЌС‚РѕРј
РЅРµ Р·Р°С‰РёС‰Р°РµС‚СЃСЏ СЃРµСЂРІРёСЃРЅС‹Рј С‚РѕРєРµРЅРѕРј.

Р•СЃР»Рё РїРѕР·Р¶Рµ РїРѕРЅР°РґРѕР±РёС‚СЃСЏ С‚РѕРєРµРЅ РІС‹Р·С‹РІР°СЋС‰РµР№ СЃРёСЃС‚РµРјС‹, РµРіРѕ РјРѕР¶РЅРѕ РїСЂРѕРІРµСЂСЏС‚СЊ СЃСѓС‰РµСЃС‚РІСѓСЋС‰РёРј
РјРµС…Р°РЅРёР·РјРѕРј **ExpectedHeaders** Р±Р»РѕРєР°: РЅР°РїСЂРёРјРµСЂ, `X-Mock-Token: <secret>`. Р­С‚Рѕ РЅРµ
С€РёС„СЂРѕРІР°РЅРёРµ, РЅРѕ РІ СЃРѕС‡РµС‚Р°РЅРёРё СЃ HTTPS Рё allowlist РґРѕСЃС‚Р°С‚РѕС‡РЅРѕ РґР»СЏ С‚РµСЃС‚РѕРІРѕРіРѕ РєРѕРЅС‚СѓСЂР°.

## 7. РќР°СЃС‚СЂРѕР№РєР° Р±Р»РѕРєР° РІ TestBuilder

```text
Р РµР¶РёРј:             РЈРґР°Р»С‘РЅРЅС‹Р№ MockServer
РђРґСЂРµСЃ MockServer:  https://spb-hubelma-dev.office.lenta.com/testBuilder
РўРѕРєРµРЅ СЃРµСЂРІРёСЃР°:     (РїСѓСЃС‚Рѕ, РµСЃР»Рё SERVICE_TOKEN РЅРµ РІРєР»СЋС‡С‘РЅ)
РџСѓС‚СЊ:              /webhook
РћР¶РёРґР°С‚СЊ Р·Р°РїСЂРѕСЃРѕРІ:  2
```

Р—Р°РїСѓСЃС‚РёС‚Рµ СЃС†РµРЅР°СЂРёР№. РџРѕРєР° Р±Р»РѕРє Р¶РґС‘С‚, РІ Р»РѕРіРµ UI РїРѕСЏРІРёС‚СЃСЏ СЃС‚СЂРѕРєР°:

```text
РњРѕРє Р·Р°СЂРµРіРёСЃС‚СЂРёСЂРѕРІР°РЅ: https://spb-hubelma-dev.office.lenta.com/testBuilder/m/<mockId>/webhook
```

Р­С‚РѕС‚ URL РїРµСЂРµРґР°С‘С‚СЃСЏ РІРЅРµС€РЅРµР№ СЃРёСЃС‚РµРјРµ. Р”Р»СЏ РїСЂРѕРІРµСЂРєРё РёР·РЅСѓС‚СЂРё РєРѕРЅС‚СѓСЂР°:

```powershell
curl.exe -X POST "https://spb-hubelma-dev.office.lenta.com/testBuilder/m/<mockId>/webhook?source=test" `
  -H "Content-Type: application/json" `
  -H "X-Token: abc" `
  --data-binary '{"name":"Ann","id":42}'
```

## 8. РЎР±РѕСЂРєР° РѕР±СЂР°Р·Р° РІСЂСѓС‡РЅСѓСЋ

```powershell
dotnet publish .\TestBuilder.MockServer\TestBuilder.MockServer.csproj `
  -c Release -r linux-x64 --self-contained true `
  -p:Version=1.1.1 -p:DebugType=None -p:DebugSymbols=false `
  -o .\publish\mockserver --source https://api.nuget.org/v3/index.json

docker build -f .\deploy\docker\Dockerfile -t testbuilder-mockserver:1.1.1 .\publish\mockserver
docker save -o .\TestBuilder.MockServer-1.1.1-docker.tar testbuilder-mockserver:1.1.1
```

## 9. РћРіСЂР°РЅРёС‡РµРЅРёСЏ

- In-memory СЃРѕСЃС‚РѕСЏРЅРёРµ, РѕРґРЅР° СЂРµРїР»РёРєР°; Р±РµР· Redis/Р‘Р”.
- РћРґРёРЅ `mockId` вЂ” РѕРґРЅР° СЃРµСЃСЃРёСЏ; РїРѕРІС‚РѕСЂРЅР°СЏ СЂРµРіРёСЃС‚СЂР°С†РёСЏ СЃРѕР·РґР°С‘С‚ РЅРѕРІС‹Р№ id.
- РўРµР»Рѕ Р·Р°РїСЂРѕСЃР° С‡РёС‚Р°РµС‚СЃСЏ С†РµР»РёРєРѕРј РІ РїР°РјСЏС‚СЊ; Р»РёРјРёС‚ Р·Р°РґР°С‘С‚СЃСЏ С‚РѕР»СЊРєРѕ СЂРµСЃСѓСЂСЃР°РјРё pod-Р°.
- TLS Р·Р°РІРµСЂС€Р°РµС‚СЃСЏ РЅР° ingress; СЃР°Рј СЃРµСЂРІРёСЃ РІРЅСѓС‚СЂРё РєР»Р°СЃС‚РµСЂР° СЂР°Р±РѕС‚Р°РµС‚ РїРѕ HTTP.

