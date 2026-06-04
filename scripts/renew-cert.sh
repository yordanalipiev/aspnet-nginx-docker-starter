#!/bin/sh

cd /home/SomeUser/aspnet-nginx-docker-starter || exit 1

docker compose run --rm certbot renew
docker compose exec nginx nginx -s reload