# ASP.NET Core + nginx + Docker + Let's Encrypt HTTPS

This project hosts an ASP.NET Core website on an Ubuntu machine using Docker Compose, nginx, No-IP Dynamic DNS, and a free Let's Encrypt SSL certificate.

Final public URLs:

```text
http://example.ddns.net   -> redirects to https://example.ddns.net
https://example.ddns.net  -> ASP.NET Core website
```

Final architecture:

```text
Internet
  |
  v
example.ddns.net
  |
  v
Router forwards ports 80 and 443
  |
  v
Ubuntu machine
  |
  v
nginx container
  |
  v
ASP.NET Core container
```

---

## Project structure

```text
aspnet-nginx-docker-starter/
├── docker-compose.yml
├── nginx/
│   ├── default-http-only.conf
│   └── default.conf
├── certbot/
│   ├── conf/
│   └── www/
├── scripts/
│   └── renew-cert.sh
└── src/
    ├── Dockerfile
    ├── MyWebApp.csproj
    └── Program.cs
```

---

## Domain

The domain used by this project is:

```text
example.ddns.net
```

It is managed through No-IP and should point to the public IP address of the home router.

Check DNS resolution:

```bash
nslookup example.ddns.net
```

Expected result:

```text
Name:    example.ddns.net
Address: <your-public-ip>
```

---

## Router configuration

The router must forward public HTTP and HTTPS traffic to the Ubuntu machine.

Find the Ubuntu machine's local LAN IP:

```bash
hostname -I
```

Example:

```text
192.168.1.50
```

Router port-forwarding rules:

```text
External TCP 80  -> Ubuntu LAN IP port 80
External TCP 443 -> Ubuntu LAN IP port 443
```

Example:

```text
80  -> 192.168.1.50:80
443 -> 192.168.1.50:443
```

Do not forward to the public IP. Forward to the Ubuntu machine's local LAN IP.

---

## Ubuntu firewall

Allow HTTP and HTTPS:

```bash
sudo ufw allow 80/tcp
sudo ufw allow 443/tcp
sudo ufw reload
sudo ufw status
```

---

## Docker Compose setup

The ASP.NET app runs internally on port `8080`.

nginx is the only public-facing service and exposes ports `80` and `443`.

`docker-compose.yml`:

```yaml
services:
  aspnet-app:
    build:
      context: ./src
      dockerfile: Dockerfile
    container_name: aspnet-app
    restart: unless-stopped
    environment:
      - ASPNETCORE_ENVIRONMENT=Production
      - ASPNETCORE_URLS=http://+:8080
    expose:
      - "8080"

  nginx:
    image: nginx:alpine
    container_name: aspnet-nginx
    restart: unless-stopped
    ports:
      - "80:80"
      - "443:443"
    volumes:
      - ./nginx/default.conf:/etc/nginx/conf.d/default.conf:ro
      - ./certbot/www:/var/www/certbot
      - ./certbot/conf:/etc/letsencrypt
    depends_on:
      - aspnet-app

  certbot:
    image: certbot/certbot
    container_name: aspnet-certbot
    volumes:
      - ./certbot/www:/var/www/certbot
      - ./certbot/conf:/etc/letsencrypt
```

---

## ASP.NET Core Dockerfile

`src/Dockerfile`:

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY MyWebApp.csproj .
RUN dotnet restore

COPY . .
RUN dotnet publish -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app

COPY --from=build /app/publish .

EXPOSE 8080

ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production

ENTRYPOINT ["dotnet", "MyWebApp.dll"]
```

---

## ASP.NET Core project file

`src/MyWebApp.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk.Web">

  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>

</Project>
```

---

## ASP.NET Core app

`src/Program.cs`:

```csharp
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders =
        ForwardedHeaders.XForwardedFor |
        ForwardedHeaders.XForwardedProto;

    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

var app = builder.Build();

app.UseForwardedHeaders();

app.MapGet("/", () => Results.Content("""
<!doctype html>
<html>
<head>
    <title>ASP.NET Core behind nginx with HTTPS</title>
</head>
<body>
    <h1>Hello from ASP.NET Core behind nginx</h1>
    <p>This site is running through HTTPS on example.ddns.net.</p>
</body>
</html>
""", "text/html"));

app.MapGet("/api/health", (HttpContext context) => new
{
    status = "ok",
    scheme = context.Request.Scheme,
    host = context.Request.Host.ToString(),
    machine = Environment.MachineName,
    timeUtc = DateTime.UtcNow
});

app.Run();
```

---

## nginx HTTP-only config

This config is used only before the SSL certificate exists.

`nginx/default-http-only.conf`:

```nginx
server {
    listen 80;
    server_name example.ddns.net;

    location /.well-known/acme-challenge/ {
        root /var/www/certbot;
    }

    location / {
        proxy_pass http://aspnet-app:8080;

        proxy_http_version 1.1;

        proxy_set_header Host $host;
        proxy_set_header X-Real-IP $remote_addr;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto http;
    }
}
```

---

## nginx HTTPS config

This config is used after the SSL certificate has been created.

`nginx/default.conf`:

```nginx
server {
    listen 80;
    server_name example.ddns.net;

    location /.well-known/acme-challenge/ {
        root /var/www/certbot;
    }

    location / {
        return 301 https://$host$request_uri;
    }
}

server {
    listen 443 ssl;
    http2 on;

    server_name example.ddns.net;

    ssl_certificate /etc/letsencrypt/live/example.ddns.net/fullchain.pem;
    ssl_certificate_key /etc/letsencrypt/live/example.ddns.net/privkey.pem;

    ssl_protocols TLSv1.2 TLSv1.3;
    ssl_prefer_server_ciphers off;

    location / {
        proxy_pass http://aspnet-app:8080;

        proxy_http_version 1.1;

        proxy_set_header Host $host;
        proxy_set_header X-Real-IP $remote_addr;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto https;

        proxy_set_header Upgrade $http_upgrade;
        proxy_set_header Connection "upgrade";
    }
}
```

---

## Important first-time certificate flow

The HTTPS nginx config cannot start before the certificate exists.

If nginx logs show this error:

```text
cannot load certificate "/etc/letsencrypt/live/example.ddns.net/fullchain.pem"
```

then nginx is using the HTTPS config too early.

Use the HTTP-only config first.

---

# First-time setup

## 1. Go to the project folder

```bash
cd ~/aspnet-nginx-docker-starter
```

---

## 2. Start nginx with HTTP-only config

```bash
cp nginx/default-http-only.conf nginx/default.conf
docker compose down
docker compose up -d --build
```

Check containers:

```bash
docker ps
```

Expected:

```text
aspnet-app     Up
aspnet-nginx   Up
```

nginx must not show:

```text
Restarting
```

---

## 3. Confirm port 80 is listening

```bash
sudo ss -tulpn | grep ':80'
```

Expected:

```text
0.0.0.0:80
```

---

## 4. Test locally

```bash
curl -I http://localhost
```

Expected:

```text
HTTP/1.1 200 OK
```

---

## 5. Test the Let's Encrypt challenge path

Create a test file:

```bash
mkdir -p certbot/www/.well-known/acme-challenge
echo "hello-certbot" > certbot/www/.well-known/acme-challenge/test
```

Test locally:

```bash
curl http://localhost/.well-known/acme-challenge/test
```

Expected:

```text
hello-certbot
```

Test externally from outside the LAN, for example using mobile data:

```text
http://example.ddns.net/.well-known/acme-challenge/test
```

Expected:

```text
hello-certbot
```

If this does not work externally, fix router port forwarding for port `80`.

---

## 6. Request the free Let's Encrypt certificate

```bash
docker compose run --rm certbot certonly \
  --webroot \
  --webroot-path /var/www/certbot \
  -d example.ddns.net \
  --email example@yahoo.com \
  --agree-tos \
  --no-eff-email
```

If successful, the certificate files will be created under:

```text
certbot/conf/live/example.ddns.net/
```

Important files:

```text
fullchain.pem
privkey.pem
```

---

## 7. Switch to HTTPS config

After the certificate exists, put the HTTPS config into:

```text
nginx/default.conf
```

Then restart nginx:

```bash
docker compose restart nginx
```

---

## 8. Test HTTP redirect and HTTPS

Test HTTP:

```bash
curl -I http://example.ddns.net
```

Expected:

```text
HTTP/1.1 301 Moved Permanently
Location: https://example.ddns.net/
```

Test HTTPS:

```bash
curl -I https://example.ddns.net
```

Expected:

```text
HTTP/2 200
```

or:

```text
HTTP/1.1 200 OK
```

Test the app health endpoint:

```bash
curl https://example.ddns.net/api/health
```

Expected example:

```json
{
  "status": "ok",
  "scheme": "https",
  "host": "example.ddns.net",
  "machine": "...",
  "timeUtc": "..."
}
```

---

# Updating the website

## Sync from Windows to Ubuntu using scp

From Windows PowerShell:

```powershell
scp -r C:\Users\SomeUser\aspnet-nginx-docker-starter example@<ubuntu-lan-ip>:~/
```

Example:

```powershell
scp -r C:\Users\SomeUser\aspnet-nginx-docker-starter example@192.168.1.50:~/
```

Then SSH into Ubuntu:

```powershell
ssh example@192.168.1.50
```

On Ubuntu:

```bash
cd ~/aspnet-nginx-docker-starter
docker compose up -d --build
```

Check logs:

```bash
docker compose logs -f
```

Test:

```bash
curl -I https://example.ddns.net
```

---

## Updating only the application code

After changing files in `src/`, sync or copy the project to Ubuntu, then rebuild:

```bash
cd ~/aspnet-nginx-docker-starter
docker compose up -d --build aspnet-app
docker compose restart nginx
```

Check:

```bash
docker ps
curl https://example.ddns.net/api/health
```

---

## Updating nginx configuration

After editing files in `nginx/`, restart nginx:

```bash
cd ~/aspnet-nginx-docker-starter
docker compose restart nginx
```

If nginx fails, check logs:

```bash
docker compose logs nginx
```

Common error:

```text
cannot load certificate
```

This means the HTTPS config is active but the certificate files do not exist or are not mounted correctly.

---

# Renewing the SSL certificate

Let's Encrypt certificates expire periodically, so they need renewal.

Test renewal:

```bash
cd ~/aspnet-nginx-docker-starter
docker compose run --rm certbot renew --dry-run
```

Run actual renewal:

```bash
docker compose run --rm certbot renew
docker compose exec nginx nginx -s reload
```

Check HTTPS:

```bash
curl -I https://example.ddns.net
```

---

## Renewal script

`scripts/renew-cert.sh`:

```bash
#!/bin/sh

cd /home/example/aspnet-nginx-docker-starter || exit 1

docker compose run --rm certbot renew
docker compose exec nginx nginx -s reload
```

Make it executable:

```bash
chmod +x scripts/renew-cert.sh
```

Run manually:

```bash
./scripts/renew-cert.sh
```

---

## Automatic certificate renewal with cron

Edit crontab:

```bash
crontab -e
```

Add:

```cron
0 3 * * * /home/example/aspnet-nginx-docker-starter/scripts/renew-cert.sh >> /home/example/aspnet-nginx-docker-starter/certbot-renew.log 2>&1
```

This runs the renewal script every day at 03:00.

Certbot only renews when renewal is needed.

Check renewal log:

```bash
cat ~/aspnet-nginx-docker-starter/certbot-renew.log
```

---

# Useful commands

Show running containers:

```bash
docker ps
```

Show Compose projects:

```bash
docker compose ls
```

Start/rebuild:

```bash
docker compose up -d --build
```

Stop:

```bash
docker compose down
```

Restart nginx:

```bash
docker compose restart nginx
```

View logs:

```bash
docker compose logs -f
```

View nginx logs only:

```bash
docker compose logs nginx
```

Check listening ports:

```bash
sudo ss -tulpn | grep -E ':80|:443|:8080'
```

Check DNS:

```bash
nslookup example.ddns.net
```

Check HTTP redirect:

```bash
curl -I http://example.ddns.net
```

Check HTTPS:

```bash
curl -I https://example.ddns.net
```

---

# Troubleshooting

## DNS works but browser cannot access the site

Check:

```bash
nslookup example.ddns.net
```

If it resolves to the public IP, DNS is fine.

Then check:

```bash
sudo ss -tulpn | grep -E ':80|:443'
docker ps
docker compose logs nginx
```

Also test from mobile data, not only from inside the LAN.

Some routers do not support NAT loopback.

---

## Certbot error: Connection refused

Example:

```text
Fetching http://example.ddns.net/.well-known/acme-challenge/...: Connection refused
```

Meaning:

```text
Let's Encrypt reached the public IP, but nothing accepted the connection on port 80.
```

Check:

```bash
sudo ss -tulpn | grep ':80'
```

Confirm router forwarding:

```text
External TCP 80 -> Ubuntu LAN IP port 80
```

Confirm nginx is running:

```bash
docker ps
docker compose logs nginx
```

---

## nginx keeps restarting

Check logs:

```bash
docker compose logs nginx
```

If you see:

```text
cannot load certificate "/etc/letsencrypt/live/example.ddns.net/fullchain.pem"
```

then nginx is using the HTTPS config before the certificate exists.

Fix:

```bash
cp nginx/default-http-only.conf nginx/default.conf
docker compose down
docker compose up -d --build
```

Then request the certificate again.

---

## No-IP resolves but does not work inside LAN

If:

```text
http://example.ddns.net
```

does not work inside the home network but works from mobile data, the router may not support NAT loopback.

Fix options:

1. Use the local Ubuntu IP inside the LAN.
2. Add an AdGuard DNS rewrite:

```text
example.ddns.net -> <ubuntu-lan-ip>
```

Example:

```text
example.ddns.net -> 192.168.1.50
```

---

# Security notes

For internet exposure:

- Keep Ubuntu updated.
- Keep Docker images updated.
- Do not expose database ports publicly.
- Do not run ASP.NET in Development mode.
- Use HTTPS.
- Forward only required ports.
- Use authentication if the website is private.

Check exposed ports:

```bash
docker ps
sudo ss -tulpn
```

Only required public ports for this website are:

```text
80
443
```