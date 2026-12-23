-- All keys share the drop hash tag. Time and order come from Redis.
local meta, queue, live, passes = KEYS[1], KEYS[2], KEYS[3], KEYS[4]
local op, member = ARGV[1], ARGV[2]
local t = redis.call('TIME')
local now = tonumber(t[1])*1000 + math.floor(tonumber(t[2])/1000)
local gen = redis.call('HGET',meta,'generation')
if op == 'tick' then
    local opens, closes, available = tonumber(ARGV[3]),tonumber(ARGV[4]),tonumber(ARGV[5])
    if now < opens-300000 or now >= closes then return 0 end
    if not gen then
        redis.call('DEL',queue,live,passes)
        gen = member
        redis.call('HSET',meta,'generation',gen,'opens',opens,'closes',closes)
        redis.call('PEXPIREAT',meta,closes+60000)
    end
    redis.call('HSET',meta,'available',available)
    local expired = redis.call('ZRANGEBYSCORE',live,'-inf',now,'LIMIT',0,256)
    for _,v in ipairs(expired) do
        redis.call('ZREM',live,v)
        redis.call('HDEL',passes,v)
    end
    if now < opens or now < tonumber(redis.call('HGET',meta,'next') or 0) then return 0 end
    local n = math.min(#ARGV-5,available-redis.call('ZCARD',live),redis.call('ZCARD',queue))
    if n <= 0 then return 0 end
    redis.call('HSET',meta,'next',now+1000)
    local batch = redis.call('ZRANGE',queue,0,n-1)
    for i,v in ipairs(batch) do
        redis.call('ZREM',queue,v)
        redis.call('ZADD',live,math.min(now+120000,closes),v)
        redis.call('HSET',passes,v,ARGV[5+i])
    end
    redis.call('PEXPIREAT',live,closes+60000)
    redis.call('PEXPIREAT',passes,closes+60000)
    return #batch
end
if not gen then return {'recovering'} end
local closes=tonumber(redis.call('HGET',meta,'closes'))
if now>=closes then return {'closed'} end
local pass=redis.call('HGET',passes,member)
if op=='consume' then
    if pass==ARGV[3] then
        redis.call('HDEL',passes,member)
        redis.call('ZREM',live,member)
    end
    return {'done'}
end
local untilMs=tonumber(redis.call('ZSCORE',live,member) or 0)
if pass and untilMs>now then return {'admitted',gen,pass,tostring(untilMs)} end
if pass then
    redis.call('HDEL',passes,member)
    redis.call('ZREM',live,member)
end
if op=='join' and not redis.call('ZSCORE',queue,member) then
    local seq=redis.call('HINCRBY',meta,'sequence',1)
    redis.call('ZADD',queue,seq,member)
    redis.call('PEXPIREAT',queue,closes+60000)
end
local rank=redis.call('ZRANK',queue,member)
if rank then return {'waiting',tostring(rank+1)} end
return {'rejoin'}
