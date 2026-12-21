# TestBuilder.MockServer — развёртывание

Сервис принимает регистрации удалённых моков от TestBuilder и обслуживает публичные
вызовы через ingress:

```text
https://spb-hubelma-dev.office.lenta.com/testBuilder/m/{mockId}/webhook
```

## Состав

```text
deploy/
  docker/Dockerfile          образ MockServer
  kind/kind-config.yaml      пример Kind с ingress-портами
  k8s/
    00-namespace.yaml        namespace testbuilder
    10-deployment.yaml       Deployment, 1 реплика
    20-service.yaml          ClusterIP :8080
    30-ingress.yaml          host + /testBuilder + TLS
    kustomization.yaml
    secret.example.yaml      необязательный SERVICE_TOKEN
```

## 1. Загрузить образ

Готовый архив: `TestBuilder.MockServer-1.1.0-docker.tar`. Он также входит в
`TestBuilder.MockServer-1.1.0-k8s-bundle.zip` вместе с linux-сборкой и каталогом `deploy`.

```powershell
docker load -i .\TestBuilder.MockServer-1.1.0-docker.tar
docker images testbuilder-mockserver
```

### Если используется Kind

```powershell
kind load docker-image testbuilder-mockserver:1.1.0 --name <cluster-name>
```

или:

```powershell
kind load image-archive .\TestBuilder.MockServer-1.1.0-docker.tar --name <cluster-name>
```

В deployment указан образ `testbuilder-mockserver:1.1.0` и `imagePullPolicy: IfNotPresent`.

### Если образ заливается в корпоративный registry

```powershell
docker tag testbuilder-mockserver:1.1.0 <registry>/<namespace>/testbuilder-mockserver:1.1.0
docker push <registry>/<namespace>/testbuilder-mockserver:1.1.0
```

Замените `image:` в `deploy/k8s/10-deployment.yaml` на новый адрес.

## 2. TLS-сертификат

Сертификат для `spb-hubelma-dev.office.lenta.com` кладётся в secret
`testbuilder-tls` в namespace `testbuilder`:

```powershell
kubectl create namespace testbuilder --dry-run=client -o yaml | kubectl apply -f -
kubectl -n testbuilder create secret tls testbuilder-tls `
  --cert=.\certs\spb-hubelma-dev.office.lenta.com.crt `
  --key=.\certs\spb-hubelma-dev.office.lenta.com.key
```

Ingress использует `ingressClassName: nginx`. Если в кластере другой ingress
controller — поменяйте класс и, при необходимости, annotations.

## 3. Применить манифесты

```powershell
kubectl apply -k .\deploy\k8s
kubectl -n testbuilder get pods,svc,ingress
```

Проверка:

```powershell
kubectl -n testbuilder port-forward svc/testbuilder-mockserver 5080:8080
# в другом окне:
curl.exe http://127.0.0.1:5080/testBuilder/healthz
```

Через ingress:

```text
https://spb-hubelma-dev.office.lenta.com/testBuilder/healthz
```

Для Kind с примером `deploy/kind/kind-config.yaml` ingress-порты проброшены как
`8080 -> 80` и `8443 -> 443`:

```text
http://127.0.0.1:8080/testBuilder/healthz
https://127.0.0.1:8443/testBuilder/healthz   (-k для self-signed)
```

Если Kind уже создан, добавьте проброс портов в его конфиг или используйте
`kubectl port-forward` / существующий ingress.

## 4. Настройки сервиса

Переменные окружения Deployment:

| Переменная | Значение |
|---|---|
| `ASPNETCORE_URLS` | `http://+:8080` |
| `PATHBASE` | `/testBuilder` |
| `PUBLIC_BASE_URL` | `https://spb-hubelma-dev.office.lenta.com/testBuilder` |
| `SERVICE_TOKEN` | необязательный; из secret `testbuilder-mockserver` |

Ingress **не должен обрезать префикс** `/testBuilder`: сервис сам использует
`PathBase=/testBuilder`. В `30-ingress.yaml` путь передаётся как есть.

Тело запросов не ограничивается:

- Kestrel: `MaxRequestBodySize = null`;
- nginx ingress: `proxy-body-size: "0"`.

## 5. Несколько вызовов и TTL

- Состояние хранится в памяти; запускайте **одну реплику**.
- Сессия живёт `max(300, TimeoutSeconds + 60)` секунд.
- После достижения `expectedRequestCount` новые вызовы до истечения TTL всё равно
  получают настроенный ответ.
- `expectedRequestCount = 0` — блок ждёт до таймаута и собирает все пришедшие вызовы.
- При рестарте pod-а активные сессии пропадают — это ожидаемо для mock-сервиса.

## 6. Доступ и токены

Сейчас **токен вызывающей системы не требуется**: любой, кто знает URL с `mockId`,
может вызвать мок. `mockId` — случайный 32-символьный идентификатор.

Опционально можно включить сервисный токен только для control API (`/api/*`):

```powershell
[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
kubectl -n testbuilder create secret generic testbuilder-mockserver `
  --from-literal=service-token='<token>'
kubectl -n testbuilder rollout restart deployment/testbuilder-mockserver
```

После этого в блоке «Прием запроса» нужно заполнить «Токен сервиса». Сервис сравнивает
его с `X-Mock-Service-Token` за постоянное время. Публичный `/m/*` endpoint при этом
не защищается сервисным токеном.

Если позже понадобится токен вызывающей системы, его можно проверять существующим
механизмом **ExpectedHeaders** блока: например, `X-Mock-Token: <secret>`. Это не
шифрование, но в сочетании с HTTPS и allowlist достаточно для тестового контура.

## 7. Настройка блока в TestBuilder

```text
Режим:             Удалённый MockServer
Адрес MockServer:  https://spb-hubelma-dev.office.lenta.com/testBuilder
Токен сервиса:     (пусто, если SERVICE_TOKEN не включён)
Путь:              /webhook
Ожидать запросов:  2
```

Запустите сценарий. Пока блок ждёт, в логе UI появится строка:

```text
Мок зарегистрирован: https://spb-hubelma-dev.office.lenta.com/testBuilder/m/<mockId>/webhook
```

Этот URL передаётся внешней системе. Для проверки изнутри контура:

```powershell
curl.exe -X POST "https://spb-hubelma-dev.office.lenta.com/testBuilder/m/<mockId>/webhook?source=test" `
  -H "Content-Type: application/json" `
  -H "X-Token: abc" `
  --data-binary '{"name":"Ann","id":42}'
```

## 8. Сборка образа вручную

```powershell
dotnet publish .\TestBuilder.MockServer\TestBuilder.MockServer.csproj `
  -c Release -r linux-x64 --self-contained true `
  -p:Version=1.1.0 -p:DebugType=None -p:DebugSymbols=false `
  -o .\publish\mockserver --source https://api.nuget.org/v3/index.json

docker build -f .\deploy\docker\Dockerfile -t testbuilder-mockserver:1.1.0 .\publish\mockserver
docker save -o .\TestBuilder.MockServer-1.1.0-docker.tar testbuilder-mockserver:1.1.0
```

## 9. Ограничения

- In-memory состояние, одна реплика; без Redis/БД.
- Один `mockId` — одна сессия; повторная регистрация создаёт новый id.
- Тело запроса читается целиком в память; лимит задаётся только ресурсами pod-а.
- TLS завершается на ingress; сам сервис внутри кластера работает по HTTP.
